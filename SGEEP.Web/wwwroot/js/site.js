// SGEEP — handlers externos compatíveis com Content-Security-Policy (sem inline scripts/onclick).
(function () {
    'use strict';

    document.addEventListener('DOMContentLoaded', function () {
        // Toggle da sidebar em ecrãs pequenos
        document.querySelectorAll('[data-sg-toggle="sidebar"]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                var sidebar = document.getElementById('sidebar');
                if (sidebar) {
                    sidebar.classList.toggle('show');
                }
            });
        });

        // Botão "Voltar" da página de erro (substitui javascript:history.back())
        document.querySelectorAll('[data-sg-action="back"]').forEach(function (btn) {
            btn.addEventListener('click', function () {
                window.history.back();
            });
        });

        // Auto-submit de formulários seguros (ex.: GET /Identity/Account/Logout)
        var autoSubmitForm = document.querySelector('form[data-sg-auto-submit="true"]');
        if (autoSubmitForm) {
            autoSubmitForm.submit();
        }

        // Modais de confirmação dinâmicos via atributos data-sg-* (evita XSS por interpolação JS)
        document.querySelectorAll('.modal').forEach(function (modalEl) {
            modalEl.addEventListener('show.bs.modal', function (event) {
                var trigger = event.relatedTarget;
                if (!trigger) return;

                var action = trigger.getAttribute('data-sg-form-action');
                var form = modalEl.querySelector('form[data-sg-confirm-form]');
                if (action && form) {
                    form.setAttribute('action', action);
                }

                var label = trigger.getAttribute('data-sg-label');
                var labelEl = modalEl.querySelector('[data-sg-confirm-label]');
                if (label !== null && labelEl) {
                    labelEl.textContent = label;
                }
            });
        });
    });
})();
