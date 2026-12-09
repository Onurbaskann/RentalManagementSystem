/*
 * Sözleşme formu alan ağacı seçicisi (Views/Shared/_SpaceTreePicker.cshtml) ve ön tahsis hatırlatması
 * (Views/Lease/_PreAllocationReminder.cshtml) için Alpine karışımları.
 * Form verisine `...window.spaceTreePicker(cfg)` ile eklenir; formda startDate, endDate (ISO yyyy-MM-dd) ve
 * tek kiracılı formlarda tenantId bulunmalıdır. Kapsam ve doluluk kararı sunucudadır; burası yalnız gösterir.
 */
(function () {
    'use strict';

    const INDENT = ['pl-0', 'pl-4', 'pl-8', 'pl-12', 'pl-16', 'pl-20', 'pl-24', 'pl-28', 'pl-32', 'pl-36', 'pl-40'];
    const STATE_LABELS = {
        Occupied: 'Dolu',
        PreAllocated: 'Ön tahsisli',
        OwnPreAllocation: 'Kiracının ön tahsisi'
    };
    const STATE_CLASSES = {
        Occupied: 'bg-rose-50 text-rose-800',
        PreAllocated: 'bg-amber-50 text-amber-900',
        OwnPreAllocation: 'bg-emerald-50 text-emerald-800'
    };

    const isIso = value => /^\d{4}-\d{2}-\d{2}/.test(value || '');

    function debounce(fn, ms) {
        let timer = null;
        return function () {
            clearTimeout(timer);
            timer = setTimeout(() => fn.apply(this, arguments), ms);
        };
    }

    window.formatIsoDate = function (iso) {
        if (!isIso(iso)) return '';
        const [y, m, d] = iso.slice(0, 10).split('-');
        return `${d}.${m}.${y}`;
    };

    window.spaceTreePicker = function (cfg) {
        const savedBilled = (id, area) => cfg.savedBilledAreas && cfg.savedBilledAreas[id] != null ? Number(cfg.savedBilledAreas[id]) : Number(area || 0);
        return {
            pickerRoots: cfg.roots || [],
            pickerMultiple: cfg.multiple !== false,
            pickerShared: !!cfg.shared,
            pickerReadOnly: !!cfg.readOnly,
            pickerFieldName: cfg.fieldName || 'SpaceIds',
            pickerLeaseId: cfg.leaseId || null,
            pickerTreeUrl: cfg.treeUrl,
            pickerQuery: '',
            pickerTrees: {},
            pickerOpen: {},
            pickerCollapsed: {},
            selectedSpaces: (cfg.selected || []).map(s => {
                const saved = savedBilled(s.id, s.area);
                const billed = cfg.billedAreas && cfg.billedAreas[s.id] != null ? Number(cfg.billedAreas[s.id]) : saved;
                return { id: Number(s.id), namePath: s.namePath, area: Number(s.area || 0), billedArea: billed, savedBilledArea: saved };
            }),

            pickerTenantId() { return this.pickerShared ? null : (Number(this.tenantId) || null); },
            pickerRangeValid() { return isIso(this.startDate) && isIso(this.endDate) && this.endDate > this.startDate; },
            selectedIds() { return this.selectedSpaces.map(s => s.id); },
            primarySpaceId() { return this.selectedSpaces.length ? this.selectedSpaces[0].id : null; },
            totalSelectedArea() { return this.selectedSpaces.reduce((sum, s) => sum + Number(s.area || 0), 0); },
            totalBilledArea() { return this.selectedSpaces.reduce((sum, s) => sum + (Number(s.billedArea) || 0), 0); },
            billedDiffers(s) { return Math.abs((Number(s.billedArea) || 0) - Number(s.area || 0)) > 0.0001; },
            billedChanged(s) { return this.billedDiffers(s) && Math.abs((Number(s.billedArea) || 0) - Number(s.savedBilledArea ?? s.area ?? 0)) > 0.0001; },
            isSelected(id) { return this.selectedSpaces.some(s => s.id === Number(id)); },
            areaText(value) { return `${Number(value || 0).toLocaleString('tr-TR', { maximumFractionDigits: 2 })} m²`; },

            m2Text(value) { return `${Number(value || 0).toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} m²`; },

            initSpaceTreePicker() {
                const refresh = debounce(() => this.refreshPickerTrees(), 250);
                this.$watch(() => `${this.startDate}|${this.endDate}|${this.pickerTenantId()}`, refresh);
                if (this.pickerRoots.length === 1) {
                    this.pickerOpen[this.pickerRoots[0].id] = true;
                    this.loadPickerRoot(this.pickerRoots[0].id);
                }
            },

            treeOf(rootId) { return this.pickerTrees[rootId] || { loading: false, error: null, nodes: [], byId: {} }; },
            isRootOpen(rootId) { return !!this.pickerOpen[rootId]; },

            toggleRoot(rootId) {
                this.pickerOpen[rootId] = !this.pickerOpen[rootId];
                if (this.pickerOpen[rootId] && !this.pickerTrees[rootId]) this.loadPickerRoot(rootId);
            },

            refreshPickerTrees() {
                Object.keys(this.pickerOpen).forEach(rootId => {
                    if (this.pickerOpen[rootId]) this.loadPickerRoot(Number(rootId));
                });
            },

            async loadPickerRoot(rootId) {
                const previous = this.pickerTrees[rootId];
                if (!this.pickerRangeValid()) {
                    this.pickerTrees[rootId] = { loading: false, error: 'Alanların durumunu görmek için geçerli bir başlangıç ve bitiş tarihi seçin.', nodes: [], byId: {}, seq: (previous?.seq || 0) + 1 };
                    return;
                }
                const seq = (previous?.seq || 0) + 1;
                this.pickerTrees[rootId] = { loading: true, error: null, nodes: previous?.nodes || [], byId: previous?.byId || {}, seq };
                const params = new URLSearchParams({ rootId, startDate: this.startDate, endDate: this.endDate });
                const tenantId = this.pickerTenantId();
                if (tenantId) params.set('tenantId', tenantId);
                if (this.pickerLeaseId) params.set('leaseId', this.pickerLeaseId);
                try {
                    const response = await fetch(`${this.pickerTreeUrl}?${params.toString()}`, { headers: { Accept: 'application/json' } });
                    if (!response.ok) throw new Error('Alan ağacı alınamadı.');
                    const data = await response.json();
                    if (this.pickerTrees[rootId].seq !== seq) return;
                    const byId = {};
                    data.nodes.forEach(node => { byId[node.id] = node; });
                    this.pickerTrees[rootId] = { loading: false, error: null, nodes: data.nodes, byId, seq };
                } catch (error) {
                    if (this.pickerTrees[rootId].seq !== seq) return;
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

            hasChildren(tree, node) { return tree.nodes.some(item => item.parentId === node.id); },

            toggleCollapse(node) { this.pickerCollapsed[node.id] = !this.pickerCollapsed[node.id]; },

            visibleNodes(rootId) {
                const tree = this.treeOf(rootId);
                const query = this.pickerQuery.trim().toLocaleLowerCase('tr-TR');
                if (query) {
                    const keep = new Set();
                    tree.nodes.forEach(node => {
                        if (node.namePath.toLocaleLowerCase('tr-TR').includes(query)) {
                            keep.add(node.id);
                            this.ancestorIds(tree, node.id).forEach(id => keep.add(id));
                        }
                    });
                    return tree.nodes.filter(node => keep.has(node.id));
                }
                const hidden = new Set();
                return tree.nodes.filter(node => {
                    if (node.parentId != null && (hidden.has(node.parentId) || this.pickerCollapsed[node.parentId])) {
                        hidden.add(node.id);
                        return false;
                    }
                    return true;
                });
            },

            indentClass(depth) { return INDENT[Math.min(depth, INDENT.length - 1)]; },

            // K52: aynı sözleşmede bir alan ile üst ya da alt alanı birlikte seçilemez (son kontrol serviste).
            nestedWithSelection(tree, node) {
                if (!this.pickerMultiple) return false;
                const ancestors = this.ancestorIds(tree, node.id);
                return this.selectedSpaces.some(selected => selected.id !== node.id
                    && (ancestors.includes(selected.id) || this.ancestorIds(tree, selected.id).includes(node.id)));
            },

            nodeDisabled(tree, node) {
                if (this.pickerReadOnly) return true;
                if (this.isSelected(node.id)) return false;
                return !node.selectable || this.nestedWithSelection(tree, node);
            },

            nodeNote(tree, node) {
                if (!node.selectable) return STATE_LABELS[node.state] || '';
                if (!this.isSelected(node.id) && this.nestedWithSelection(tree, node)) return 'Üst ya da alt alan seçili';
                return STATE_LABELS[node.state] || '';
            },

            nodeNoteClass(node) { return STATE_CLASSES[node.state] || 'bg-slate-100 text-slate-700'; },

            toggleNode(tree, node) {
                if (this.nodeDisabled(tree, node)) return;
                if (this.isSelected(node.id)) { this.removeSpace(node.id); return; }
                const saved = savedBilled(node.id, node.area);
                const entry = { id: node.id, namePath: node.namePath, area: Number(node.area || 0), billedArea: saved, savedBilledArea: saved };
                this.selectedSpaces = this.pickerMultiple ? [...this.selectedSpaces, entry] : [entry];
            },

            removeSpace(id) {
                if (this.pickerReadOnly) return;
                this.selectedSpaces = this.selectedSpaces.filter(s => s.id !== Number(id));
            },

            // Seçili alanın yüklü ağaçtaki güncel durumu seçilemezse (tarih değişti) uyarı metni.
            selectedProblem(space) {
                for (const tree of Object.values(this.pickerTrees)) {
                    const node = tree.byId[space.id];
                    if (node && !node.selectable) return `${STATE_LABELS[node.state] || 'Uygun değil'}: seçilen tarih aralığında bu alan alınamaz.`;
                }
                return '';
            },

            hasSelectedProblems() { return this.selectedSpaces.some(space => this.selectedProblem(space) !== ''); }
        };
    };

    /*
     * Ön tahsis hatırlatması. Sunucu (LeaseApplicationRules.PlaceAsync) kaldırılacak ön tahsis kimlik kümesini
     * ShownPreAllocationIds ile birebir karşılaştırır; bu yüzden gösterilen liste = önizlemedeki toRemove kimlikleridir.
     * Kapsam dışı ön tahsisin ad/tarihi gelmez (K65); varsa taslak kaydedilemez (hasOutOfScopeRemoval).
     * Formda previewTenantIds() tanımlı olmalıdır.
     */
    window.leasePreAllocationReminder = function (cfg) {
        return {
            preview: { toConvert: [], toRemove: [], hasOutOfScopeRemoval: false },
            previewLoading: false,
            previewError: null,
            preShownIds: (cfg.shownIds || []).map(Number),
            preConfirm: !!cfg.confirm,
            previewUrl: cfg.previewUrl,
            previewSeq: 0,

            preHasItems() { return this.preview.toConvert.length > 0 || this.preview.toRemove.length > 0 || this.preview.hasOutOfScopeRemoval; },
            preBlocksSubmit() { return this.preview.hasOutOfScopeRemoval; },
            preNeedsConfirm() { return this.preview.toRemove.length > 0; },
            preSubmitBlocked() { return this.preBlocksSubmit() || (this.preNeedsConfirm() && !this.preConfirm); },

            initPreAllocationReminder() {
                const refresh = debounce(() => this.refreshPreAllocation(), 250);
                this.$watch(() => `${this.selectedIds().join(',')}|${this.previewTenantIds().join(',')}|${this.startDate}|${this.endDate}`, refresh);
                this.refreshPreAllocation();
            },

            async refreshPreAllocation() {
                const spaceIds = this.selectedIds();
                const tenantIds = this.previewTenantIds();
                const seq = ++this.previewSeq;
                if (!spaceIds.length || !tenantIds.length || !isIso(this.startDate) || !isIso(this.endDate) || this.endDate <= this.startDate) {
                    this.preview = { toConvert: [], toRemove: [], hasOutOfScopeRemoval: false };
                    this.preShownIds = [];
                    this.preConfirm = false;
                    return;
                }
                const params = new URLSearchParams({ startDate: this.startDate, endDate: this.endDate });
                spaceIds.forEach(id => params.append('spaceIds', id));
                tenantIds.forEach(id => params.append('tenantIds', id));
                this.previewLoading = true;
                this.previewError = null;
                try {
                    const response = await fetch(`${this.previewUrl}?${params.toString()}`, { headers: { Accept: 'application/json' } });
                    if (!response.ok) throw new Error('Ön tahsis durumu alınamadı.');
                    const data = await response.json();
                    if (seq !== this.previewSeq) return;
                    this.preview = { toConvert: data.toConvert, toRemove: data.toRemove, hasOutOfScopeRemoval: data.hasOutOfScopeRemoval };
                    this.preShownIds = data.toRemove.map(item => item.id);
                    if (data.toRemove.length === 0) this.preConfirm = false;
                } catch (error) {
                    if (seq === this.previewSeq) this.previewError = error.message;
                } finally {
                    if (seq === this.previewSeq) this.previewLoading = false;
                }
            }
        };
    };
})();
