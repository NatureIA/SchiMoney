/* Theme preference is local to this browser; it does not affect financial data. */
(() => {
  'use strict';
  const key = 'atlas-ui-theme';
  const root = document.documentElement;
  const getCurrent = () => root.getAttribute('data-atlas-theme') === 'dark' ? 'dark' : 'light';
  const mobile = window.matchMedia('(max-width:760px)');
  const device = window.matchMedia('(prefers-color-scheme:dark)');
  const mobileKey = root.dataset.atlasMobileThemeKey;
  const read = (k) => { try { return localStorage.getItem(k); } catch (_) { return null; } };
  const valid = v => ['light','dark','auto'].includes(v);
  let desktopPreference = valid(read(key)) ? read(key) : 'light';
  let mobilePreference = valid(read(mobileKey)) ? read(mobileKey) : desktopPreference;
  const resolve = v => v === 'auto' ? (device.matches ? 'dark' : 'light') : v;
  const toggle = document.getElementById('atlasThemeToggle');
  if (!toggle) return;
  const mobileToggle = document.getElementById('atlasMobileThemeToggle');

  const apply = (value) => {
    const theme = value === 'dark' ? 'dark' : 'light';
    if (theme === 'dark') root.setAttribute('data-atlas-theme', 'dark');
    else root.removeAttribute('data-atlas-theme');
    toggle.setAttribute('aria-pressed', String(theme === 'dark'));
    toggle.setAttribute('aria-label', theme === 'dark' ? 'Ativar tema claro' : 'Ativar tema escuro');
    if (mobileToggle) {
      mobileToggle.setAttribute('aria-pressed', String(theme === 'dark'));
      mobileToggle.setAttribute('aria-label', theme === 'dark' ? 'Ativar tema claro' : 'Ativar tema escuro');
    }
    const text = toggle.querySelector('.theme-toggle-text');
    const icon = toggle.querySelector('.theme-toggle-icon');
    const state = toggle.querySelector('.theme-toggle-state');
    if (text) text.textContent = theme === 'dark' ? 'Tema claro' : 'Tema escuro';
    if (icon) icon.textContent = theme === 'dark' ? '☀' : '☾';
    if (state) state.textContent = theme === 'dark' ? 'ESCURO' : 'CLARO';
    const themeMeta = document.querySelector('meta[name="theme-color"]');
    if (themeMeta) themeMeta.setAttribute('content', theme === 'dark' ? '#08090b' : '#6350e8');
  };
  const sync = () => {
    const before = getCurrent();
    apply(resolve(mobile.matches ? mobilePreference : desktopPreference));
    document.querySelectorAll('[data-atlas-theme-choice]').forEach(button => {
      button.setAttribute('aria-pressed', String(button.dataset.atlasThemeChoice === (mobile.matches ? mobilePreference : desktopPreference)));
    });
    if (before !== getCurrent()) document.dispatchEvent(new Event('atlas-theme-change'));
  };
  const setMobile = value => {
    if (!valid(value)) return;
    mobilePreference = value;
    try { localStorage.setItem(mobileKey,value); } catch (_) {}
    sync();
  };
  sync();
  toggle.addEventListener('click', () => {
    desktopPreference = getCurrent() === 'dark' ? 'light' : 'dark';
    try { localStorage.setItem(key, desktopPreference); } catch (_) {}
    sync();
  });
  mobileToggle?.addEventListener('click', () => setMobile(getCurrent() === 'dark' ? 'light' : 'dark'));
  document.querySelectorAll('[data-atlas-theme-choice]').forEach(button => {
    button.addEventListener('click', () => {
      const value=button.dataset.atlasThemeChoice;
      if(mobile.matches){setMobile(value);return;}
      if(!valid(value))return;
      desktopPreference=value;
      try { localStorage.setItem(key,value); } catch (_) {}
      sync();
    });
  });
  if (device.addEventListener) {
    device.addEventListener('change', sync);
    mobile.addEventListener('change', sync);
  } else {
    device.addListener(sync);
    mobile.addListener(sync);
  }
})();
