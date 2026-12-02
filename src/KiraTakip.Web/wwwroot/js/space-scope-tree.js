/*
 * Yetki kapsamı ağaç seçicisi (Views/Shared/_SpaceScopeTree.cshtml) için Alpine bileşeni.
 * Yalnız gösterir: bir ata işaretlenince torunlar "mirasla kapsamda" görünür ve gönderilmez (K14);
 * form yalnız işaretlenen en üst Id'leri gönderir. Kapsam ve doğrulama sunucudadır.
 */
(function () {
    'use strict';

    window.spaceScopeTree = function (rawConfig) {
        let cfg = {};
        let ready = true;
        try {
            cfg = JSON.parse(rawConfig);
        } catch (error) {
            ready = false;
        }
        const parentById = {};
        (cfg.nodes || []).forEach(node => { parentById[node.id] = node.parentId; });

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

            isInherited(id) { return ready && ancestorsOf(id).some(ancestor => this.scopeSelected[ancestor]); },
            isChecked(id, el) { return ready ? !!this.scopeSelected[id] || this.isInherited(id) : el.defaultChecked; },
            isVisible(id) { return !ancestorsOf(id).some(ancestor => this.scopeCollapsed[ancestor]); },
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
