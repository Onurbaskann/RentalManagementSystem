/*
 * Uni Ortak Bileşenler (Alpine.js modülleri)
 * - uniSelect: Projedeki tek düz açılır liste (<uni-select>); arama kutusu showSearch ile (tag helper search=auto|true|false)
 * - uniTreeSelect: Tekli alan/hiyerarşi seçimi için aramalı açılır ağaç (<uni-tree-select>)
 * - uniTenantScope: Kiracı kullanıcısı alan kapsamı + anlık arama (<uni-tenant-scope>)
 */
(function () {
    'use strict';

    function trLower(value) {
        return (value || '').toString().toLocaleLowerCase('tr');
    }

    function dispatchInputChange(inputEl) {
        if (!inputEl) return;
        inputEl.dispatchEvent(new Event('input', { bubbles: true }));
        inputEl.dispatchEvent(new Event('change', { bubbles: true }));
    }

    document.addEventListener('alpine:init', function () {
        Alpine.data('uniSelect', function (rawConfig) {
            let cfg = {};
            try { cfg = typeof rawConfig === 'string' ? JSON.parse(rawConfig) : (rawConfig || {}); } catch (_) { cfg = {}; }

            const items = (cfg.items || []).map(function (item) {
                return {
                    value: String(item.value ?? ''),
                    label: String(item.label ?? ''),
                    subtext: item.subtext ? String(item.subtext) : '',
                    disabled: Boolean(item.disabled),
                    haystack: trLower((item.label || '') + ' ' + (item.subtext || ''))
                };
            });

            return {
                open: false,
                query: '',
                value: String(cfg.value ?? ''),
                invalidAttempted: cfg.invalidAttempted ? String(cfg.invalidAttempted) : '',
                placeholder: cfg.placeholder || 'Seçin',
                allowClear: Boolean(cfg.allowClear),
                disabled: Boolean(cfg.disabled),
                autoSubmit: Boolean(cfg.autoSubmit),
                showSearch: Boolean(cfg.showSearch),
                activeIndex: 0,
                items: items,
                modelSetter: null,
                modelGetter: null,

                // alpine-items: seçenekler sayfada değişir (örn. kiracıya göre sözleşmeler). Model varsa yeniden eşlenir;
                // seçili değer listeden çıkarsa boş seçeneğe, o da yoksa ilk etkin seçeneğe düşer.
                setItems(list) {
                    this.items = (list || []).map(function (item) {
                        return {
                            value: String(item.value ?? ''),
                            label: String(item.label ?? ''),
                            subtext: item.subtext ? String(item.subtext) : '',
                            disabled: Boolean(item.disabled),
                            haystack: trLower((item.label || '') + ' ' + (item.subtext || ''))
                        };
                    });
                    const wanted = this.modelGetter ? String(this.modelGetter() ?? '') : this.value;
                    const match = this.items.find(i => i.value === wanted);
                    if (match) { this.value = match.value; return; }
                    const fallback = this.items.find(i => i.value === '') || this.items.find(i => !i.disabled);
                    this.value = fallback ? fallback.value : '';
                },

                // alpine-model: tarayıcı select'indeki x-model gibi iki yönlü. Model listede bir değer taşıyorsa o seçilir;
                // taşımıyorsa sunucunun seçtiği değer modele yazılır. Seçim değişince model güncellenir.
                bindModel(getter, setter) {
                    this.modelSetter = setter;
                    this.modelGetter = getter;
                    const adopt = (raw) => {
                        const v = raw == null ? '' : String(raw);
                        if (v === this.value) return true;
                        const match = this.items.find(i => i.value.toLocaleLowerCase('tr') === v.toLocaleLowerCase('tr'));
                        if (!match) return false;
                        this.value = match.value;
                        this.invalidAttempted = '';
                        return true;
                    };
                    if (!adopt(getter()) && this.value !== '') setter(this.value);
                    // Listede olmayan model değeri: boş seçenek varsa ona düşer (tarayıcı select'i boş görünürdü).
                    this.$watch(getter, raw => { if (!adopt(raw) && this.items.some(i => i.value === '')) this.value = ''; });
                },

                get filtered() {
                    const q = trLower(this.query.trim());
                    if (!q) return this.items;
                    return this.items.filter(function (i) { return i.haystack.includes(q); });
                },

                get selectedItem() {
                    const val = this.value;
                    if (!val) return null;
                    return this.items.find(function (i) { return i.value === val; }) || null;
                },

                get displayLabel() {
                    if (this.selectedItem) return this.selectedItem.label;
                    if (this.invalidAttempted) return this.invalidAttempted;
                    return '';
                },

                get hasValue() {
                    return Boolean(this.selectedItem || this.invalidAttempted);
                },

                toggle() {
                    if (this.disabled) return;
                    this.open = !this.open;
                    if (this.open) {
                        this.query = '';
                        const idx = this.filtered.findIndex(i => i.value === this.value);
                        this.activeIndex = idx >= 0 ? idx : 0;
                        this.$nextTick(() => { if (this.$refs.search) this.$refs.search.focus(); });
                    }
                },

                close() {
                    this.open = false;
                    this.query = '';
                },

                move(delta) {
                    const list = this.filtered;
                    if (!list.length) return;
                    this.activeIndex = (this.activeIndex + delta + list.length) % list.length;
                },

                chooseActive() {
                    const list = this.filtered;
                    if (list[this.activeIndex] && !list[this.activeIndex].disabled) {
                        this.select(list[this.activeIndex]);
                    }
                },

                select(item) {
                    if (!item || item.disabled) return;
                    // Ref kapanıştan önce alınır: aramada tıklanan satır close() ile listeden silinir ve
                    // silinmiş elemandan $refs çözülemez (değer forma/alpine-model'e geçmezdi).
                    const input = this.$refs.hiddenInput;
                    const trigger = this.$refs.trigger;
                    this.value = item.value;
                    this.invalidAttempted = '';
                    if (this.modelSetter) this.modelSetter(item.value);
                    this.close();
                    if (trigger) trigger.focus();
                    this.$nextTick(() => {
                        dispatchInputChange(input);
                        if (this.autoSubmit && input && input.form) {
                            input.form.submit();
                        }
                    });
                },

                clear() {
                    if (this.disabled) return;
                    this.value = '';
                    this.invalidAttempted = '';
                    if (this.modelSetter) this.modelSetter('');
                    this.close();
                    this.$nextTick(() => {
                        dispatchInputChange(this.$refs.hiddenInput);
                        if (this.autoSubmit && this.$refs.hiddenInput && this.$refs.hiddenInput.form) {
                            this.$refs.hiddenInput.form.submit();
                        }
                    });
                }
            };
        });

        Alpine.data('uniTreeSelect', function (rawConfig) {
            let cfg = {};
            try { cfg = typeof rawConfig === 'string' ? JSON.parse(rawConfig) : (rawConfig || {}); } catch (_) { cfg = {}; }

            const byId = {};
            const childrenById = {};
            const nodes = (cfg.nodes || []).map(function (n) {
                const node = {
                    id: String(n.id),
                    value: String(n.value ?? ''),
                    label: String(n.label ?? ''),
                    pathLabel: String(n.pathLabel ?? n.label ?? ''),
                    parentId: n.parentId ? String(n.parentId) : null,
                    depth: Number(n.depth || 0),
                    hasChildren: Boolean(n.hasChildren),
                    selectable: Boolean(n.selectable),
                    badge: n.badge ? String(n.badge) : '',
                    haystack: trLower((n.label || '') + ' ' + (n.pathLabel || '') + ' ' + (n.badge || ''))
                };
                byId[node.id] = node;
                if (node.parentId) {
                    if (!childrenById[node.parentId]) childrenById[node.parentId] = [];
                    childrenById[node.parentId].push(node.id);
                }
                return node;
            });

            function ancestorsOf(id) {
                const out = [];
                let cur = byId[id] ? byId[id].parentId : null;
                while (cur) {
                    out.push(cur);
                    cur = byId[cur] ? byId[cur].parentId : null;
                }
                return out;
            }

            const initialCollapsed = {};
            nodes.forEach(function (n) {
                if (n.hasChildren && n.depth >= 1) {
                    initialCollapsed[n.id] = true;
                }
            });

            const initialVal = String(cfg.value ?? '');
            if (initialVal) {
                const selectedNode = nodes.find(function (n) { return n.selectable && n.value === initialVal; });
                if (selectedNode) {
                    ancestorsOf(selectedNode.id).forEach(function (aid) { delete initialCollapsed[aid]; });
                }
            }

            return {
                open: false,
                query: '',
                value: initialVal,
                invalidAttempted: cfg.invalidAttempted ? String(cfg.invalidAttempted) : '',
                placeholder: cfg.placeholder || 'Alan seçin',
                allowClear: Boolean(cfg.allowClear),
                disabled: Boolean(cfg.disabled),
                autoSubmit: Boolean(cfg.autoSubmit),
                collapsed: initialCollapsed,
                nodes: nodes,

                get selectedNode() {
                    const val = this.value;
                    if (!val) return null;
                    return this.nodes.find(function (n) { return n.selectable && n.value === val; }) || null;
                },

                get displayLabel() {
                    if (this.selectedNode) return this.selectedNode.pathLabel || this.selectedNode.label;
                    if (this.invalidAttempted) return this.invalidAttempted;
                    return '';
                },

                get hasValue() {
                    return Boolean(this.selectedNode || this.invalidAttempted);
                },

                get matchingIds() {
                    const q = trLower(this.query.trim());
                    if (!q) return null;
                    const visible = {};
                    this.nodes.forEach(function (n) {
                        if (n.haystack.includes(q)) {
                            visible[n.id] = true;
                            ancestorsOf(n.id).forEach(function (aid) { visible[aid] = true; });
                        }
                    });
                    return visible;
                },

                get visibleNodes() {
                    const matchMap = this.matchingIds;
                    if (matchMap) {
                        return this.nodes.filter(function (n) { return Boolean(matchMap[n.id]); });
                    }
                    return this.nodes.filter(n => !ancestorsOf(n.id).some(aid => this.collapsed[aid]));
                },

                isCollapsed(id) {
                    return !this.query.trim() && Boolean(this.collapsed[id]);
                },

                toggleNodeCollapse(id) {
                    this.collapsed[id] = !this.collapsed[id];
                },

                toggle() {
                    if (this.disabled) return;
                    this.open = !this.open;
                    if (this.open) {
                        this.query = '';
                        this.$nextTick(() => { if (this.$refs.search) this.$refs.search.focus(); });
                    }
                },

                close() {
                    this.open = false;
                    this.query = '';
                },

                onRowClick(node) {
                    if (node.selectable) {
                        this.select(node);
                    } else if (node.hasChildren) {
                        this.toggleNodeCollapse(node.id);
                    }
                },

                select(node) {
                    if (!node || !node.selectable) return;
                    const input = this.$refs.hiddenInput; // uniSelect.select ile aynı neden: close() sonrası $refs çözülemez
                    this.value = node.value;
                    this.invalidAttempted = '';
                    this.close();
                    this.$nextTick(() => {
                        dispatchInputChange(input);
                        if (this.autoSubmit && input && input.form) {
                            input.form.submit();
                        }
                    });
                },

                clear() {
                    if (this.disabled) return;
                    this.value = '';
                    this.invalidAttempted = '';
                    this.close();
                    this.$nextTick(() => {
                        dispatchInputChange(this.$refs.hiddenInput);
                        if (this.autoSubmit && this.$refs.hiddenInput && this.$refs.hiddenInput.form) {
                            this.$refs.hiddenInput.form.submit();
                        }
                    });
                }
            };
        });

        Alpine.data('uniTenantScope', function (initialAllSpaces) {
            return {
                allSpaces: Boolean(initialAllSpaces),
                query: '',
                matches(text) {
                    const q = trLower(this.query.trim());
                    if (!q) return true;
                    return trLower(text).includes(q);
                }
            };
        });

        Alpine.data('uniPermissionTree', function (initialNodes, config) {
            return {
                open: false,
                query: '',
                nodes: (initialNodes || []).map(function (node) { return Object.assign({}, node, { expanded: false }); }),
                config: config || {},

                get filteredNodes() {
                    const q = trLower(this.query.trim());
                    if (!q) return this.nodes;
                    return this.nodes.filter(function (node) {
                        return trLower(node.label).includes(q)
                            || (node.children || []).some(function (child) { return trLower(child.label).includes(q); });
                    });
                },

                get summary() {
                    const selectedNodes = this.nodes.filter(function (node) { return node.selected; }).length;
                    const selectedChildren = this.nodes.flatMap(function (node) { return node.children || []; })
                        .filter(function (child) { return child.selected; }).length;
                    if (selectedNodes === 0) return this.config.emptySelectionText || '';
                    const childText = selectedChildren > 0 ? ', ' + selectedChildren + ' ' + (this.config.childCountLabel || '') : '';
                    const suffix = this.config.summarySuffix ? ' ' + this.config.summarySuffix : '';
                    return selectedNodes + ' ' + (this.config.nodeCountLabel || '') + childText + suffix;
                },

                isIndeterminate(node) {
                    if (!node.selected || !node.children || node.children.length === 0) return false;
                    const selectedCount = node.children.filter(function (child) { return child.selected; }).length;
                    return selectedCount > 0 && selectedCount < node.children.length;
                },

                childVisible(node, child) {
                    const q = trLower(this.query.trim());
                    if (!q) return true;
                    return trLower(child.label).includes(q) || trLower(node.label).includes(q);
                },

                isFirstInGroup(node) {
                    return this.filteredNodes.findIndex(function (item) { return item.groupLabel === node.groupLabel; })
                        === this.filteredNodes.indexOf(node);
                },

                toggleNode(node) {
                    node.selected = !node.selected;
                    (node.children || []).forEach(function (child) { child.selected = node.selected; });
                },

                toggleExpanded(node) {
                    node.expanded = !node.expanded;
                },

                toggleChild(node, child) {
                    child.selected = !child.selected;
                    if (child.selected && !node.selected) node.selected = true;
                }
            };
        });
    });
})();
