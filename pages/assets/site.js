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

async function loadDownloads() {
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

// Draw the two edges of a ribbon with a quiet area behind the headline.
function drawWaves() {
  const svg = document.querySelector('#waves');
  const draw = (name, attributes) => {
    const element = document.createElementNS(svg.namespaceURI, name);
    for (const [key, value] of Object.entries(attributes)) element.setAttribute(key, value);
    svg.append(element);
  };
  for (let i = 0; i < 58; i++) {
    const t = i / 57;
    const d = `M-20 ${228 + t * 338}
      C260 ${202 + t * 380} 340 ${640 - t * 326} 740 ${543 + t * 148}
      S1330 ${134 + t * 590} 1620 ${334 - t * 153}`;
    draw('path', { d, fill: 'none', stroke: 'url(#ocean)', 'stroke-width': .95,
      opacity: .12 + .41 * (1 - t) ** 2 + .24 * t ** 5 });
  }
  for (let i = 0; i < 160; i++) {
    const x = (i * 613) % 1600;
    if (x > 405 && x < 1195) continue;
    draw('circle', { cx: x, cy: (i * 239) % 540, r: i % 6 === 0 ? 1.7 : .9,
      fill: x < 800 ? '#63efd5' : '#9baaff', opacity: .14 + i % 7 / 12 });
  }
}

function initPreview() {
  const screen = document.querySelector('.screen');
  const graphs = [
    '0,31 10,23 18,26 29,12 38,17 46,14 54,23 63,19 74,8 81,12 90,5 100,2',
    '0,25 10,20 21,22 31,11 42,16 53,8 63,19 76,13 84,14 96,4 100,6',
    '0,28 11,20 20,23 29,8 42,15 51,12 60,26 71,17 81,19 90,9 100,5'
  ];
  screen.querySelectorAll('.metrics>div').forEach((metric, i) => {
    metric.insertAdjacentHTML('beforeend', `<svg class="spark" viewBox="0 0 100 40" aria-hidden="true">
      <defs><linearGradient id="fade${i}" x2="0" y2="1">
        <stop stop-color="currentColor" stop-opacity=".32"/><stop offset="1" stop-color="currentColor" stop-opacity="0"/>
      </linearGradient></defs>
      <polygon points="0,40 ${graphs[i]} 100,40" fill="url(#fade${i})"/>
      <polyline points="${graphs[i]}" fill="none" stroke="currentColor" stroke-width="2" stroke-linejoin="round"/>
    </svg>`);
  });
  const dashboard = screen.cloneNode(true);
  const tabs = document.querySelectorAll('[data-view]');
  for (const tab of tabs) {
    tab.addEventListener('click', () => {
      for (const other of tabs) other.setAttribute('aria-pressed', other === tab);
      const view = dashboard.cloneNode(true);
      const name = tab.dataset.view;
      view.querySelector('h2').textContent = tab.textContent.trim();
      if (name === 'builds') {
        view.querySelector('.metrics').remove();
        view.querySelector('h3').textContent = 'Builds by environment';
        view.querySelector('tbody').insertAdjacentHTML('beforeend',
          '<tr><td>Android</td><td>2.3.8 (81)</td><td>Preview</td><td><span>Finished</span></td><td>3 hr ago</td></tr>');
      }
      if (name === 'downloads') {
        view.querySelector('.metrics').remove();
        view.querySelector('.builds').innerHTML = `<h3>Download history</h3>
          <table><thead><tr><th>File</th><th>Size</th><th>Saved</th><th>Status</th></tr></thead>
          <tbody><tr><td>atlas-2.4.0.aab</td><td>42 MB</td><td>2 min ago</td><td><span>Verified</span></td></tr>
          <tr><td>atlas-2.3.9.apk</td><td>68 MB</td><td>1 hr ago</td><td><span>Verified</span></td></tr></tbody></table>`;
      }
      if (name === 'analytics') {
        view.querySelector('.builds').innerHTML = `<h3>Performance by platform</h3>
          <table><thead><tr><th>Platform</th><th>Builds</th><th>Successful</th><th>Avg. duration</th></tr></thead>
          <tbody><tr><td>Android</td><td>72</td><td>69</td><td>5m 32s</td></tr>
          <tr><td>iOS</td><td>56</td><td>54</td><td>8m 12s</td></tr></tbody></table>`;
      }
      screen.replaceChildren(...view.childNodes);
    });
  }
}

if (typeof document !== 'undefined') {
  initMenu();
  loadDownloads();
  drawWaves();
  initPreview();
}
