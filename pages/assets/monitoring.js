(() => {
  const tag = document.currentScript.dataset.tag;
  if (!tag || location.origin !== 'https://michealmueller.github.io' ||
      !location.pathname.startsWith('/BuildFinch/')) return;

  const key = 'BuildFinch.analytics.v1';
  const settings = document.createElement('button');
  settings.type = 'button';
  const status = document.createElement('span');
  status.setAttribute('role', 'status');
  status.hidden = true;
  document.querySelector('footer .wrap').append(settings, status);

  function readChoice() {
    try {
      const choice = localStorage.getItem(key);
      if (choice !== null) return choice;
      // Verify we can save an opt-out before starting on a first visit.
      localStorage.setItem(key, 'default');
      return 'default';
    } catch {
      return null;
    }
  }

  let started = false;
  function render(choice) {
    const enabled = choice === 'default' || choice === 'yes';
    settings.textContent = enabled ? 'Turn off analytics' : 'Turn on analytics';
    status.hidden = choice !== null;
    status.textContent = status.hidden ? '' : 'Analytics are off because browser storage is unavailable.';
    if (started && !enabled) {
      // Reload without the SDK to stop its listeners, including in other open tabs.
      location.reload();
    } else if (enabled && !started) {
      started = true;
      const queue = window.betterstack = (...args) => queue.q.push(args);
      queue.q = [];
      queue.l = Date.now();
      queue('init', { environment: 'production' });
      const script = document.createElement('script');
      script.async = true;
      script.crossOrigin = 'anonymous';
      script.src = 'https://betterstack.net/b.js?t=' + encodeURIComponent(tag);
      document.head.append(script);
    }
  }

  settings.onclick = () => {
    const choice = started ? 'no' : 'yes';
    try {
      localStorage.setItem(key, choice);
    } catch {
      status.hidden = false;
      status.textContent = started
        ? 'Could not save your choice. Analytics are still on.'
        : 'Could not save your choice. Analytics are still off.';
      return;
    }
    render(choice);
  };
  window.addEventListener('storage', event => {
    if (event.key === key || event.key === null) render(readChoice());
  });
  window.addEventListener('pageshow', event => {
    if (event.persisted) render(readChoice());
  });
  render(readChoice());
})();
