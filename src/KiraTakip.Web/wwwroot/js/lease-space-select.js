/*
 * Sözleşme formunun alan adımına özel Alpine karışımları: faturalanan m² ve ön tahsis hatırlatması
 * (Views/Lease/_LeaseSpaceSelect.cshtml, _PreAllocationReminder.cshtml). Ağaç seçici wwwroot/js/uni-space-tree-select.js'tedir.
 */
(function () {
    'use strict';

    const isIso = value => /^\d{4}-\d{2}-\d{2}/.test(value || '');

    function debounce(fn, ms) {
        let timer = null;
        return function () {
            clearTimeout(timer);
            timer = setTimeout(() => fn.apply(this, arguments), ms);
        };
    }

    window.leaseBilledEntry = function (cfg) {
        const savedBilled = (id, area) => cfg.savedBilledAreas && cfg.savedBilledAreas[id] != null ? Number(cfg.savedBilledAreas[id]) : Number(area || 0);
        return entry => {
            const saved = savedBilled(entry.id, entry.area);
            const billed = cfg.billedAreas && cfg.billedAreas[entry.id] != null ? Number(cfg.billedAreas[entry.id]) : saved;
            return { ...entry, billedArea: billed, savedBilledArea: saved };
        };
    };

    window.leaseBilledAreas = function () {
        return {
            totalBilledArea() { return this.selectedSpaces.reduce((sum, s) => sum + (Number(s.billedArea) || 0), 0); },
            billedDiffers(s) { return Math.abs((Number(s.billedArea) || 0) - Number(s.area || 0)) > 0.0001; },
            billedChanged(s) { return this.billedDiffers(s) && Math.abs((Number(s.billedArea) || 0) - Number(s.savedBilledArea ?? s.area ?? 0)) > 0.0001; }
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
