/*
 * Yetki kapsamı ağaç seçicisi (<uni-scope-tree> / Views/Shared/Uni/_UniScopeTree.cshtml) için Alpine bileşeni.
 * Yalnız gösterir: bir ata işaretlenince torunlar "mirasla kapsamda" görünür ve gönderilmez (K14);
 * form yalnız işaretlenen en üst Id'leri gönderir. Arama yapıldığında eşleşen düğümler ve üst dalları açık görünür.
 */
(function () {
    'use strict';

    function trLower(value) {
        return (value || '').toString().toLocaleLowerCase('tr');
    }

    window.spaceScopeTree = function (rawConfig) {
        let cfg = {};
        let ready = true;
        try {
            cfg = JSON.parse(rawConfig);
        } catch (error) {
            ready = false;
        }
        const parentById = {};
        const textById = {};
        const allIds = [];
        (cfg.nodes || []).forEach(node => {
            parentById[node.id] = node.parentId;
            textById[node.id] = trLower(node.text || '');
            allIds.push(node.id);
        });

        const ancestorsOf = id => {
            const out = [];
            let current = parentById[id];
            while (current != null) {
                out.push(current);
                current = parentById[current];
            }
            return out;
        };

        const selected = {};
        (cfg.selected || []).forEach(id => { selected[id] = true; });

        return {
            scopeSelected: selected,
            scopeCollapsed: {},
            scopeQuery: '',

            get matchingMap() {
                const q = trLower(this.scopeQuery.trim());
                if (!q) return null;
                const map = {};
                allIds.forEach(id => {
                    if ((textById[id] || '').includes(q)) {
                        map[id] = true;
                        ancestorsOf(id).forEach(aid => { map[aid] = true; });
                    }
                });
                return map;
            },

            get hasMatches() {
                const map = this.matchingMap;
                if (!map) return allIds.length > 0;
                return Object.keys(map).length > 0;
            },

            isCollapsed(id) { return !this.scopeQuery.trim() && !!this.scopeCollapsed[id]; },
            isInherited(id) { return ready && ancestorsOf(id).some(ancestor => this.scopeSelected[ancestor]); },
            isChecked(id, el) { return ready ? !!this.scopeSelected[id] || this.isInherited(id) : el.defaultChecked; },
            isVisible(id) {
                const map = this.matchingMap;
                if (map) return !!map[id];
                return !ancestorsOf(id).some(ancestor => this.scopeCollapsed[ancestor]);
            },
            toggleCollapse(id) { this.scopeCollapsed[id] = !this.scopeCollapsed[id]; },

            toggleNode(id, checked) {
                if (this.isInherited(id)) return;
                if (checked) {
                    this.scopeSelected[id] = true;
                } else {
                    delete this.scopeSelected[id];
                }
            }
        };
    };
})();
