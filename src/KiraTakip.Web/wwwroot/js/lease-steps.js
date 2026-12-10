/*
 * Sözleşme formlarının adım akışı (Views/Lease/_LeaseStepHeader.cshtml).
 * Form verisine `...window.leaseSteps([...])` ile eklenir; form stepDone(key) metodunu tanımlamalıdır.
 * Adım tanımı: { key, needs: [önceki adım anahtarları], need: 'Önce … seçin', optional: bool }.
 * Kilit yalnız görseldir (inert): alanlar disabled yapılmaz, form gönderiminde değerleri korunur.
 */
(function () {
    'use strict';

    window.leaseSteps = function (steps) {
        return {
            leaseStepDefs: steps,

            stepDef(key) { return this.leaseStepDefs.find(step => step.key === key) || null; },

            stepLocked(key) {
                if (this.readOnly) return false;
                const def = this.stepDef(key);
                return !!def && (def.needs || []).some(need => !this.stepDone(need));
            },

            stepState(key) {
                if (this.readOnly) return 'done';
                // Kilit önce bakılır: varsayılan değeri dolu gelen adım (bugünkü tarih, vade günü) ön koşulu eksikken tamam görünmesin.
                if (this.stepLocked(key)) return 'locked';
                if (this.stepDone(key)) return 'done';
                const def = this.stepDef(key);
                if (def && def.optional) return 'optional';
                const current = this.leaseStepDefs.find(step => !step.optional && !this.stepDone(step.key) && !this.stepLocked(step.key));
                return current && current.key === key ? 'current' : 'todo';
            },

            stepLockText(key) {
                const def = this.stepDef(key);
                const missing = def ? (def.needs || []).find(need => !this.stepDone(need)) : null;
                return missing ? (this.stepDef(missing)?.need || '') : '';
            }
        };
    };
})();
