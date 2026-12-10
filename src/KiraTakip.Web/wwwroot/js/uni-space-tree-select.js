/*
 * Projedeki tek alan ağacı seçicisi: <uni-space-tree-select> (Views/Shared/Uni/_UniSpaceTreeSelect.cshtml).
 * - Statik kip: düğümler sayfayla gelir (UniTreeItem), bileşen kendi x-data'sıyla çalışır ve gizli input(lar)ı yazar.
 * - Sözleşme kipi (embedded): form verisine `...window.uniSpaceTreeSelect(cfg)` ile eklenir; kökler cfg.treeUrl'den
 *   tarih ve kiracıya göre yüklenir. Seçilemeyen alanlar (dolu, başka kiracının ön tahsisi, kiralanamaz) gizlenir;
 *   yalnız seçilebilir alt alanı olan üst düğümler yapı olarak görünür. Karar sunucudadır; burası yalnız gösterir.
 * Tekli/çoklu seçim cfg.multiple ile seçilir. Çoklu seçimde bir alan ile üst/alt alanı birlikte seçilemez (K52).
 */
(function () {
    'use strict';

    const INDENT = ['pl-0', 'pl-4', 'pl-8', 'pl-12', 'pl-16', 'pl-20', 'pl-24', 'pl-28', 'pl-32', 'pl-36', 'pl-40'];
    const STATE_LABELS = {
        Occupied: 'Dolu',
        PreAllocated: 'Başka kiracıya ön tahsisli',
        OwnPreAllocation: 'Ön tahsisli'
    };
    const STATE_CLASSES = {
        Occupied: 'bg-rose-50 text-rose-800',
        PreAllocated: 'bg-amber-50 text-amber-900',
        OwnPreAllocation: 'bg-amber-50 text-amber-900'
    };

    const isIso = value => /^\d{4}-\d{2}-\d{2}/.test(value || '');
    const trLower = value => (value || '').toString().toLocaleLowerCase('tr-TR');
    const emptyTree = () => ({ loading: false, error: null, nodes: [], byId: {} });

    function debounce(fn, ms) {
        let timer = null;
        return function () {
            clearTimeout(timer);
            timer = setTimeout(() => fn.apply(this, arguments), ms);
        };
    }

    function dispatchInputChange(input) {
        input.dispatchEvent(new Event('input', { bubbles: true }));
        input.dispatchEvent(new Event('change', { bubbles: true }));
    }

    window.formatIsoDate = function (iso) {
        if (!isIso(iso)) return '';
        const [y, m, d] = iso.slice(0, 10).split('-');
        return `${d}.${m}.${y}`;
    };

    function remoteNode(node) {
        return {
            id: String(node.id),
            value: String(node.id),
            parentId: node.parentId == null ? null : String(node.parentId),
            name: node.name,
            namePath: node.namePath,
            depth: Number(node.depth || 0),
            area: Number(node.area || 0),
            state: node.state || null,
            selectable: !!node.selectable,
            badge: ''
        };
    }

    // UniTreeBuilder düz düğümlerini (ebeveyn çocuktan önce) kök başına ağaçlara böler.
    function buildStatic(items) {
        const roots = [];
        const trees = {};
        const rootOf = {};
        (items || []).forEach(item => {
            const node = {
                id: String(item.id),
                value: String(item.value ?? ''),
                parentId: item.parentId ? String(item.parentId) : null,
                name: item.label,
                namePath: item.pathLabel || item.label,
                depth: Number(item.depth || 0),
                area: 0,
                state: null,
                selectable: !!item.selectable && String(item.value ?? '') !== '',
                badge: item.badge || ''
            };
            const rootId = node.parentId && rootOf[node.parentId] ? rootOf[node.parentId] : node.id;
            rootOf[node.id] = rootId;
            if (rootId === node.id) {
                roots.push({ id: node.id, name: node.name });
                trees[rootId] = emptyTree();
            }
            trees[rootId].nodes.push(node);
            trees[rootId].byId[node.id] = node;
        });
        return { roots, trees };
    }

    window.uniSpaceTreeSelect = function (cfg) {
        const remote = !!cfg.treeUrl;
        const decorate = typeof cfg.decorate === 'function' ? cfg.decorate : entry => entry;
        const entryOf = node => decorate({ id: String(node.id), value: String(node.value ?? node.id), namePath: node.namePath, area: Number(node.area || 0) });
        const built = remote ? { roots: (cfg.roots || []).map(r => ({ id: String(r.id), name: r.name })), trees: {} } : buildStatic(cfg.nodes);
        const availCache = new WeakMap();
        let loadSeq = 0;

        let initial = [];
        if (remote) {
            initial = (cfg.selected || []).map(s => entryOf({ id: s.id, namePath: s.namePath, area: s.area }));
        } else {
            const wanted = (Array.isArray(cfg.value) ? cfg.value : [cfg.value]).map(v => trLower(v)).filter(v => v !== '');
            Object.values(built.trees).forEach(tree => tree.nodes.forEach(node => {
                if (node.selectable && wanted.includes(trLower(node.value))) initial.push(entryOf(node));
            }));
            if (cfg.multiple !== true) initial = initial.slice(0, 1);
        }

        return {
            pickerRoots: built.roots,
            pickerTrees: built.trees,
            pickerRemote: remote,
            pickerMultiple: cfg.multiple === true,
            pickerShared: !!cfg.shared,
            pickerReadOnly: !!cfg.readOnly,
            pickerDisabled: !!cfg.disabled,
            pickerLeaseId: cfg.leaseId || null,
            pickerTreeUrl: cfg.treeUrl || null,
            pickerPlaceholder: cfg.placeholder || 'Alan seçin',
            pickerAllowClear: !!cfg.allowClear,
            pickerAutoSubmit: !!cfg.autoSubmit,
            pickerInvalid: cfg.invalidAttempted ? String(cfg.invalidAttempted) : '',
            pickerQuery: '',
            pickerOpen: {},
            pickerCollapsed: {},
            pickerPanelOpen: false,
            selectedSpaces: initial,

            pickerTenantId() { return this.pickerShared ? null : (Number(this.tenantId) || null); },
            pickerRangeValid() { return !this.pickerRemote || (isIso(this.startDate) && isIso(this.endDate) && this.endDate > this.startDate); },
            selectedIds() { return this.selectedSpaces.map(s => s.value); },
            primarySpaceId() { return this.selectedSpaces.length ? this.selectedSpaces[0].value : null; },
            totalSelectedArea() { return this.selectedSpaces.reduce((sum, s) => sum + Number(s.area || 0), 0); },
            isSelected(id) { return this.selectedSpaces.some(s => s.id === String(id)); },
            areaText(value) { return `${Number(value || 0).toLocaleString('tr-TR', { maximumFractionDigits: 2 })} m²`; },
            m2Text(value) { return `${Number(value || 0).toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} m²`; },
            nodeAreaText(node) { return Number(node.area || 0) > 0 ? this.m2Text(node.area) : '—'; },

            // Açılır panel: çoklu seçimde açık kalır; dışarı tıklama, Esc veya Tamam kapatır. Tekli seçimde seçimle kapanır.
            pickerCanOpen() { return !this.pickerReadOnly && !this.pickerDisabled && this.pickerRangeValid(); },
            togglePickerPanel() { this.pickerPanelOpen ? this.closePickerPanel(false) : this.openPickerPanel(); },
            openPickerPanel() {
                if (!this.pickerCanOpen()) return;
                this.pickerPanelOpen = true;
                this.$nextTick(() => this.$refs.pickerSearch?.focus());
            },
            closePickerPanel(focusTrigger) {
                if (!this.pickerPanelOpen) return;
                this.pickerPanelOpen = false;
                if (focusTrigger) this.$nextTick(() => this.$refs.pickerTrigger?.focus());
            },
            pickerSummary() {
                if (!this.selectedSpaces.length) return this.pickerInvalid;
                if (!this.pickerMultiple) return this.selectedSpaces[0].namePath;
                const count = `${this.selectedSpaces.length} alan seçildi`;
                return this.pickerRemote ? `${count} · ${this.m2Text(this.totalSelectedArea())} fiziksel` : count;
            },
            pickerHasValue() { return this.selectedSpaces.length > 0 || this.pickerInvalid !== ''; },
            pickerRangeText() { return `${window.formatIsoDate(this.startDate)} – ${window.formatIsoDate(this.endDate)}`; },
            pickerSearching() { return this.pickerQuery.trim() !== ''; },
            rootNode(rootId) { return this.treeOf(rootId).byId[rootId] || null; },
            rootSelectable(rootId) { const node = this.rootNode(rootId); return !!node && (node.selectable || this.isSelected(node.id)); },
            childNodes(rootId) { return this.visibleNodes(rootId).filter(node => node.id !== String(rootId)); },
            rootVisible(rootId) { return !this.pickerSearching() || this.visibleNodes(rootId).length > 0; },
            rootExpanded(rootId) { return this.pickerSearching() || this.isRootOpen(rootId); },
            rootEmpty(rootId) {
                const tree = this.treeOf(rootId);
                return !tree.loading && !tree.error && tree.nodes.length > 0 && !this.rootSelectable(rootId) && this.childNodes(rootId).length === 0;
            },
            loadedRootCount() { return this.pickerRoots.filter(root => this.treeOf(root.id).nodes.length > 0).length; },
            nodeMatches(node) { return trLower(`${node.namePath} ${node.badge}`).includes(trLower(this.pickerQuery.trim())); },
            pickerMatchCount() {
                return this.pickerRoots.reduce((sum, root) => {
                    const tree = this.treeOf(root.id);
                    const avail = this.availableIds(tree);
                    return sum + tree.nodes.filter(node => avail.has(node.id) && this.nodeMatches(node)).length;
                }, 0);
            },

            initSpaceTreePicker() {
                if (this.pickerRemote) {
                    const refresh = debounce(() => this.refreshPickerTrees(), 250);
                    this.$watch(() => `${this.startDate}|${this.endDate}|${this.pickerTenantId()}`, refresh);
                    if (this.pickerRoots.length === 1) {
                        this.pickerOpen[this.pickerRoots[0].id] = true;
                        this.loadPickerRoot(this.pickerRoots[0].id);
                    }
                    return;
                }
                // Statik kipte veri hazırdır: kökler açık gelir, seçili alanın üst dalları da açılır.
                this.pickerRoots.forEach(root => { this.pickerOpen[root.id] = true; });
                Object.entries(this.pickerTrees).forEach(([rootId, tree]) => {
                    this.selectedSpaces.forEach(space => {
                        if (!tree.byId[space.id]) return;
                        this.pickerOpen[rootId] = true;
                        this.ancestorIds(tree, space.id).forEach(id => { this.pickerCollapsed[id] = false; });
                    });
                });
            },

            treeOf(rootId) { return this.pickerTrees[rootId] || emptyTree(); },
            isRootOpen(rootId) { return !!this.pickerOpen[rootId]; },

            toggleRoot(rootId) {
                this.pickerOpen[rootId] = !this.pickerOpen[rootId];
                if (this.pickerRemote && this.pickerOpen[rootId] && !this.pickerTrees[rootId]) this.loadPickerRoot(rootId);
            },

            // Tarih/kiracı değişince açık kökler yenilenir; kapalı ama yüklü kökler atılır, açılınca yeniden yüklenir.
            refreshPickerTrees() {
                Object.keys(this.pickerTrees).forEach(rootId => {
                    if (!this.pickerOpen[rootId]) delete this.pickerTrees[rootId];
                });
                Object.keys(this.pickerOpen).forEach(rootId => {
                    if (this.pickerOpen[rootId]) this.loadPickerRoot(rootId);
                });
            },

            async loadPickerRoot(rootId) {
                const previous = this.pickerTrees[rootId];
                if (!this.pickerRangeValid()) {
                    this.pickerTrees[rootId] = { loading: false, error: 'Alanların durumunu görmek için geçerli bir başlangıç ve bitiş tarihi seçin.', nodes: [], byId: {}, seq: ++loadSeq };
                    return;
                }
                const seq = ++loadSeq;
                this.pickerTrees[rootId] = { loading: true, error: null, nodes: previous?.nodes || [], byId: previous?.byId || {}, seq };
                const params = new URLSearchParams({ rootId, startDate: this.startDate, endDate: this.endDate });
                const tenantId = this.pickerTenantId();
                if (tenantId) params.set('tenantId', tenantId);
                if (this.pickerLeaseId) params.set('leaseId', this.pickerLeaseId);
                try {
                    const response = await fetch(`${this.pickerTreeUrl}?${params.toString()}`, { headers: { Accept: 'application/json' } });
                    if (!response.ok) throw new Error('Alan ağacı alınamadı.');
                    const data = await response.json();
                    if (this.pickerTrees[rootId]?.seq !== seq) return;
                    const nodes = data.nodes.map(remoteNode);
                    const byId = {};
                    nodes.forEach(node => { byId[node.id] = node; });
                    this.pickerTrees[rootId] = { loading: false, error: null, nodes, byId, seq };
                } catch (error) {
                    if (this.pickerTrees[rootId]?.seq !== seq) return;
                    this.pickerTrees[rootId] = { loading: false, error: error.message, nodes: [], byId: {}, seq };
                }
            },

            ancestorIds(tree, id) {
                const out = [];
                let current = tree.byId[id];
                while (current && current.parentId != null && tree.byId[current.parentId]) {
                    out.push(current.parentId);
                    current = tree.byId[current.parentId];
                }
                return out;
            },

            // Sözleşme kipinde görünen düğümler: seçilebilir ya da seçili olanlar ve bunların üst dalları.
            // Düğümler ön sıralı geldiği için tersten gezmek çocukları ebeveynden önce işler.
            availableIds(tree) {
                if (!this.pickerRemote) return new Set(tree.nodes.map(node => node.id));
                const signature = this.selectedSpaces.map(s => s.id).join(',');
                const cached = availCache.get(tree);
                if (cached && cached.signature === signature && cached.count === tree.nodes.length) return cached.ids;
                const ids = new Set();
                for (let i = tree.nodes.length - 1; i >= 0; i--) {
                    const node = tree.nodes[i];
                    if (node.selectable || this.isSelected(node.id) || ids.has(node.id)) {
                        ids.add(node.id);
                        if (node.parentId != null) ids.add(node.parentId);
                    }
                }
                availCache.set(tree, { signature, count: tree.nodes.length, ids });
                return ids;
            },

            hasChildren(tree, node) {
                const avail = this.availableIds(tree);
                return tree.nodes.some(item => item.parentId === node.id && avail.has(item.id));
            },

            // Alt dallar varsayılan kapalı gelir; yalnız kullanıcının açtığı düğüm (false) açık kalır.
            isCollapsed(id) { return this.pickerCollapsed[id] !== false; },
            toggleCollapse(node) { this.pickerCollapsed[node.id] = !this.isCollapsed(node.id); },

            visibleNodes(rootId) {
                const root = String(rootId);
                const tree = this.treeOf(root);
                const avail = this.availableIds(tree);
                const query = trLower(this.pickerQuery.trim());
                if (query) {
                    const keep = new Set();
                    tree.nodes.forEach(node => {
                        if (avail.has(node.id) && this.nodeMatches(node)) {
                            keep.add(node.id);
                            this.ancestorIds(tree, node.id).forEach(id => keep.add(id));
                        }
                    });
                    return tree.nodes.filter(node => keep.has(node.id));
                }
                const hidden = new Set();
                return tree.nodes.filter(node => {
                    if (node.id === root) return true;
                    if (!avail.has(node.id)
                        || (node.parentId != null && (hidden.has(node.parentId) || (node.parentId !== root && this.isCollapsed(node.parentId))))) {
                        hidden.add(node.id);
                        return false;
                    }
                    return true;
                });
            },

            indentClass(depth) { return INDENT[Math.min(depth, INDENT.length - 1)]; },

            nestedWithSelection(tree, node) {
                if (!this.pickerMultiple) return false;
                const ancestors = this.ancestorIds(tree, node.id);
                return this.selectedSpaces.some(selected => selected.id !== node.id
                    && (ancestors.includes(selected.id) || this.ancestorIds(tree, selected.id).includes(node.id)));
            },

            nodeDisabled(tree, node) {
                if (this.pickerReadOnly || this.pickerDisabled) return true;
                if (this.isSelected(node.id)) return false;
                return !node.selectable || this.nestedWithSelection(tree, node);
            },

            nodeNote(tree, node) {
                if (node.selectable && !this.isSelected(node.id) && this.nestedWithSelection(tree, node)) return 'Üst ya da alt alan seçili';
                // Sözleşme kipinde seçilemeyen düğüm yalnız yapı olarak (seçilebilir alt alanı için) görünür; durum etiketi yanıltır.
                if (this.pickerRemote && !node.selectable && !this.isSelected(node.id)) return '';
                return STATE_LABELS[node.state] || node.badge || '';
            },

            nodeNoteClass(node) { return STATE_CLASSES[node.state] || 'bg-slate-100 text-slate-700'; },

            toggleNode(tree, node) {
                if (this.nodeDisabled(tree, node)) return;
                if (this.isSelected(node.id)) {
                    // Tekli seçimde seçili satıra tıklamak yalnız paneli kapatır; boşaltma allow-clear ya da kaldır düğmesiyledir.
                    if (this.pickerMultiple) this.removeSpace(node.id);
                    else this.closePickerPanel(true);
                    return;
                }
                const entry = entryOf(node);
                this.selectedSpaces = this.pickerMultiple ? [...this.selectedSpaces, entry] : [entry];
                this.pickerInvalid = '';
                this.notifyPickerChange(!this.pickerMultiple);
            },

            removeSpace(id) {
                if (this.pickerReadOnly || this.pickerDisabled) return;
                this.selectedSpaces = this.selectedSpaces.filter(s => s.id !== String(id));
                this.notifyPickerChange(false);
            },

            clearPicker() {
                if (this.pickerReadOnly || this.pickerDisabled) return;
                this.selectedSpaces = [];
                this.pickerInvalid = '';
                this.notifyPickerChange(true);
            },

            // Statik kipte gizli inputlara change yayar, auto-submit ise formu gönderir.
            // Ref'ler kapanıştan önce alınır: tıklanan satır kapanışta DOM'dan çıkabilir.
            notifyPickerChange(close) {
                const values = this.$refs.pickerValues;
                const form = this.$refs.pickerTrigger ? this.$refs.pickerTrigger.form : null;
                if (close) this.closePickerPanel(true);
                if (!values) return;
                this.$nextTick(() => {
                    values.querySelectorAll('input[type=hidden]').forEach(dispatchInputChange);
                    if (this.pickerAutoSubmit && form) form.submit();
                });
            },

            // Seçili alanın yüklü ağaçtaki güncel durumu seçilemezse (tarih ya da kiracı değişti) uyarı metni.
            selectedProblem(space) {
                if (!this.pickerRemote) return '';
                for (const tree of Object.values(this.pickerTrees)) {
                    const node = tree.byId[space.id];
                    if (node && !node.selectable) return `${STATE_LABELS[node.state] || 'Uygun değil'}: seçilen tarih aralığında bu alan alınamaz.`;
                }
                return '';
            },

            hasSelectedProblems() { return this.selectedSpaces.some(space => this.selectedProblem(space) !== ''); }
        };
    };

    // Statik kip: <uni-space-tree-select items="..."> kendi x-data'sıyla çalışır.
    window.uniSpaceTreeSelectStandalone = function (raw) {
        let cfg = {};
        try { cfg = typeof raw === 'string' ? JSON.parse(raw) : (raw || {}); } catch (_) { cfg = {}; }
        return {
            ...window.uniSpaceTreeSelect(cfg),
            init() { this.initSpaceTreePicker(); }
        };
    };
})();
