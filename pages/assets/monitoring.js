(() => {
  const tag = document.currentScript.dataset.tag;
  if (!tag || location.origin !== 'https://michealmueller.github.io' ||
      !location.pathname.startsWith('/BuildFinch/')) return;

  const key = 'BuildFinch.analytics.v1';
  const readChoice = () => {
    try { return localStorage.getItem(key); }
    catch { return null; }
  };
  const notice = document.createElement('section');
  notice.className = 'analytics-choice wrap';
  notice.setAttribute('aria-label', 'Website analytics');
  notice.innerHTML = `
    <p>May we use Better Stack to measure page visits and performance?
      <a href="/BuildFinch/privacy/#website">Privacy details</a></p>
    <button type="button">Allow analytics</button>
    <button type="button">Keep off</button>`;
  const [allow, decline] = notice.querySelectorAll('button');
  const settings = document.createElement('button');
  settings.type = 'button';
  document.querySelector('footer .wrap').append(settings);
  document.querySelector('header').after(notice);

  let started = false;
  function render(choice) {
    const enabled = choice === 'yes';
    notice.hidden = enabled || choice === 'no';
    settings.textContent = enabled ? 'Turn off analytics' : 'Analytics settings';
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

  function choose(choice) {
    try { localStorage.setItem(key, choice); }
    catch {
      notice.querySelector('p').textContent = 'Your browser could not save your choice. Analytics require browser storage.';
      return;
    }
    render(choice);
  }
  allow.onclick = () => choose('yes');
  decline.onclick = () => choose('no');
  settings.onclick = () => {
    if (started) choose('no');
    else {
      notice.hidden = false;
      allow.focus();
    }
  };
  window.addEventListener('storage', event => {
    if (event.key === key || event.key === null) render(readChoice());
  });
  window.addEventListener('pageshow', event => {
    if (event.persisted) render(readChoice());
  });
  render(readChoice());
})();
