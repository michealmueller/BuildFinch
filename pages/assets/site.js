const repository = 'michealmueller/qops';
const releases = 'https://github.com/' + repository + '/releases';

// Only use complete, stable releases. Construct links on the repository's own origin.
export function releaseLinks(release, targets) {
  const tag = release.tag_name;
  if (release.draft || release.prerelease || typeof tag !== 'string' || !/^\d+\.\d+\.\d+$/.test(tag)) return;
  const files = targets.map(target => 'QuantumOps-' + tag + '-' + target);
  const names = release.assets.filter(asset => asset.state === 'uploaded' && asset.size > 0).map(asset => asset.name);
  if (![...files, 'SHA256SUMS.txt', 'updates.json', 'updates.json.sig'].every(file => names.includes(file))) return;
  return files.map(file => releases + '/download/' + tag + '/' + file);
}

async function loadDownloads(platform) {
  const buttons = [...document.querySelectorAll('[data-file]')];
  try {
    const response = await fetch('https://api.github.com/repos/' + repository + '/releases/latest', {
      credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(6000)
    });
    if (!response.ok) return;
    const release = await response.json();
    const links = releaseLinks(release, buttons.map(button => button.dataset.file));
    if (!links) return;
    buttons.forEach((button, i) => { button.href = links[i]; });
    if (platform?.file) document.querySelector('#primary').href = document.querySelector(`[data-file="${platform.file}"]`).href;
    document.querySelectorAll('[data-version]').forEach(label => {
      label.textContent = 'v' + release.tag_name + ' release notes';
    });
  } catch {
    // The HTML already links to the public release page if the API is unavailable.
  }
}

function initMenu() {
  const menu = document.querySelector('#menu');
  menu.hidden = false;
  menu.addEventListener('click', () => {
    menu.setAttribute('aria-expanded', menu.getAttribute('aria-expanded') !== 'true');
  });
  document.querySelector('#nav').addEventListener('click', () => menu.setAttribute('aria-expanded', 'false'));
  document.addEventListener('keydown', event => {
    if (event.key === 'Escape' && menu.getAttribute('aria-expanded') === 'true') {
      menu.setAttribute('aria-expanded', 'false');
      menu.focus();
    }
  });
}

export function desktopPlatform(ua, touchPoints = 0) {
  if (/Android|Mobile|iPhone|iPad|CrOS/i.test(ua)) return;
  if (/Windows NT/i.test(ua)) return { name: 'Windows', icon: 'windows', file: 'win-x64.msi' };
  if (/Macintosh/i.test(ua) && touchPoints < 2) return { name: 'macOS', icon: 'apple' };
  if (/Linux (x86_64|amd64)/i.test(ua)) return { name: 'Linux', icon: 'linux', file: 'linux-x64.tar.gz' };
}

function initTour(tour) {
  const choices = [...tour.querySelectorAll('button')];
  function select(active) {
    for (const button of choices) {
      const selected = button === active;
      button.setAttribute('aria-expanded', selected);
      button.setAttribute('aria-disabled', selected);
      document.getElementById(button.getAttribute('aria-controls')).hidden = !selected;
    }
  }
  for (const button of choices) {
    button.addEventListener('click', () => {
      select(button);
      if (matchMedia('(max-width: 800px)').matches) button.scrollIntoView({ block: 'start' });
    });
  }
  select(choices[0]);
  tour.classList.add('interactive');
  if ('IntersectionObserver' in window) {
    const observer = new IntersectionObserver(entries => {
      if (entries[0].isIntersecting) {
        tour.classList.add('in-view');
        observer.disconnect();
      }
    });
    observer.observe(tour);
  }
}

function initShowcase(showcase) {
  const switches = [...showcase.querySelectorAll('.tour-switch button')];
  function show(active) {
    for (const button of switches) {
      button.setAttribute('aria-pressed', button === active);
      document.getElementById(button.getAttribute('aria-controls')).hidden = button !== active;
    }
  }
  showcase.querySelectorAll('.tour').forEach(initTour);
  for (const button of switches) button.addEventListener('click', () => show(button));
  function showLinkedTour() {
    const target = location.hash === '#monitoring' ? 'operations' : 'builds';
    show(switches.find(button => button.getAttribute('aria-controls') === target));
  }
  window.addEventListener('hashchange', () => {
    if (location.hash === '#monitoring' || location.hash === '#features') showLinkedTour();
  });
  showLinkedTour();
  showcase.classList.add('ready');
}

function initLighting() {
  const glass = document.querySelector('.glass');
  const motion = matchMedia('(prefers-reduced-motion: no-preference) and (hover: hover)');
  glass.addEventListener('pointermove', event => {
    if (!motion.matches) return;
    const bounds = glass.getBoundingClientRect();
    glass.style.setProperty('--x', (event.clientX - bounds.left) + 'px');
    glass.style.setProperty('--y', (event.clientY - bounds.top) + 'px');
  });
}

if (typeof document !== 'undefined') {
  if (document.querySelector('#menu')) initMenu();
  const demo = document.querySelector('#demo video');
  if (demo) {
    const poster = document.querySelector('#demo button');
    const play = () => {
      poster.hidden = true;
      demo.hidden = false;
      demo.focus({ preventScroll: true });
      // If playback is blocked, leave native controls and the download link available.
      demo.play().catch(() => {});
    };
    demo.hidden = true;
    poster.hidden = false;
    poster.addEventListener('click', play);
    document.querySelector('.hero a[href="#demo"]').addEventListener('click', event => {
      if (!event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey) play();
    });
  }
  document.querySelectorAll('.showcase').forEach(initShowcase);
  if (document.querySelector('.glass')) initLighting();
  const primary = document.querySelector('#primary');
  const platform = primary && desktopPlatform(navigator.userAgent, navigator.maxTouchPoints);
  if (platform) {
    primary.querySelector('span').textContent = 'Download for ' + platform.name;
    primary.querySelector('use').setAttribute('href', 'assets/icons.svg#' + platform.icon);
    if (!platform.file) primary.href = '#mac';
  }
  loadDownloads(platform);
}
