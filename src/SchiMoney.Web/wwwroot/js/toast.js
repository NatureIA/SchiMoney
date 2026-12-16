(() => {
  'use strict';

  // Presentation only. Existing server flash messages and undo forms are reused.
  if (!document.body.classList.contains('app-body')) return;
  const stack = document.createElement('div');
  stack.className = 'atlas-toast-stack';
  stack.setAttribute('aria-label', 'Mensagens das operações');
  document.body.appendChild(stack);

  function present(toast) {
    if (toast.dataset.atlasPresented === 'true') return;
    toast.dataset.atlasPresented = 'true';
    const error = toast.classList.contains('error');
    let message = Array.from(toast.children).find(el => el.tagName === 'SPAN');
    if (!message) {
      message = document.createElement('span');
      for (const node of Array.from(toast.childNodes)) {
        if (node.nodeType === 3) message.appendChild(node);
      }
      toast.prepend(message);
    }
    message.classList.add('atlas-toast-message');
    const symbol = document.createElement('span');
    symbol.className = 'atlas-toast-symbol';
    symbol.setAttribute('aria-hidden', 'true');
    symbol.textContent = error ? '!' : '✓';
    toast.prepend(symbol);

    const close = document.createElement('button');
    close.type = 'button';
    close.className = 'atlas-toast-close';
    close.setAttribute('aria-label', 'Fechar mensagem');
    close.textContent = '×';
    toast.appendChild(close);
    const undo = !!toast.querySelector('form');
    // Allow extra time to use the existing undo action.
    const lifetime = undo ? 10000 : 3000;
    let remaining = lifetime, started = 0, timer = null;
    let hovering = false, focused = false, closed = false;
    function dismiss() {
      if (closed) return;
      closed = true;
      if (timer !== null) window.clearTimeout(timer);
      if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
        toast.remove();
        return;
      }
      toast.classList.add('atlas-toast-leaving');
      const remove = () => toast.remove();
      toast.addEventListener('animationend', remove, { once: true });
      // Fallback if an animation is interrupted or disabled by the browser.
      window.setTimeout(remove, 240);
    }
    function pause() {
      if (timer === null) return;
      window.clearTimeout(timer);
      timer = null;
      remaining = Math.max(0, remaining - (Date.now() - started));
    }
    function resume() {
      if (closed || hovering || focused || timer !== null) return;
      started = Date.now();
      timer = window.setTimeout(dismiss, remaining);
    }
    close.addEventListener('click', dismiss);
    toast.addEventListener('mouseenter', () => { hovering = true; pause(); });
    toast.addEventListener('mouseleave', () => { hovering = false; resume(); });
    toast.addEventListener('focusin', () => { focused = true; pause(); });
    toast.addEventListener('focusout', event => {
      if (!toast.contains(event.relatedTarget)) { focused = false; resume(); }
    });
    stack.appendChild(toast);
    resume();
  }

  function show(message, type = 'success') {
    if (typeof message !== 'string' || !message.trim()) return;
    const error = type === 'error';
    const toast = document.createElement('div');
    toast.className = 'toast ' + (error ? 'error' : 'success');
    toast.setAttribute('role', error ? 'alert' : 'status');
    toast.setAttribute('aria-atomic', 'true');
    toast.textContent = message;
    present(toast);
  }

  window.AtlasToast = Object.freeze({ show });
  // Move flash messages, including their untouched antiforgery-enabled undo forms.
  document.querySelectorAll('main.content > .toast.success, main.content > .toast.error').forEach(present);

  // Server-rejected financial forms retain their full inline validation details.
  const invalid = document.querySelector('form.finance-form .validation-summary-errors, form[action*="SaveInstallments"] .validation-summary-errors');
  if (invalid && invalid.textContent.trim()) {
    show('Não foi possível salvar. Confira os campos indicados.', 'error');
  }
})();
