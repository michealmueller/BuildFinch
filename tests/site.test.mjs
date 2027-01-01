// Requires Node.js 22.7+ and PowerShell 7. Run node --test tests/site.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash, createPublicKey } from 'node:crypto';
import { readFileSync, existsSync, mkdtempSync, readdirSync, rmSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { tmpdir } from 'node:os';
import { runInNewContext } from 'node:vm';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { desktopPlatform, releaseLinks } from '../pages/assets/site.js';

const root = new URL('../', import.meta.url);
const preview = mkdtempSync(join(tmpdir(), 'buildfinch-guides-'));
test.after(() => rmSync(preview, { recursive: true, force: true }));
execFileSync('pwsh', ['-NoProfile', '-File', 'docs/build-guides.ps1', '-OutputDirectory', preview], { cwd: root });
const home = pathToFileURL(join(preview, 'site', 'index.html'));
const privacy = new URL('privacy/index.html', home);
const signing = new URL('signing/index.html', home);
const downloads = new URL('downloads/index.html', home);
const html = readFileSync(home, 'utf8');
const files = [...html.matchAll(/data-file="([^"]+)"/g)].map(match => match[1]);
const expected = ['win-x64.msi', 'osx-arm64.pkg', 'osx-x64.pkg', 'linux-x64.tar.gz', 'x86_64.AppImage', 'linux-x64.flatpak'];
const names = [...expected.map(file => 'BuildFinch-4.0.1-' + file), 'SHA256SUMS.txt', 'updates.json', 'updates.json.sig',
  'SHA256SUMS.txt.sig', 'BuildFinch-4.0.1.cdx.json', 'BuildFinch-4.0.1-win-x64.msix', 'BuildFinch-4.0.1-x86_64.AppImage.zsync'];
const assets = names.map(name => ({ name, size: 123, state: 'uploaded', browser_download_url: 'https://example.org' }));
const release = { tag_name: '4.0.1', assets };

test('six downloads and verification files use the project origin and exclude the Store upload', () => {
  assert.deepEqual(files, expected);
  const links = releaseLinks(release);
  const base = 'https://github.com/michealmueller/BuildFinch/releases/download/4.0.1/';
  for (const file of expected) assert.equal(links[file], base + 'BuildFinch-4.0.1-' + file);
  assert.equal(links.sbom, base + 'BuildFinch-4.0.1.cdx.json');
  assert.equal(links.checksums, base + 'SHA256SUMS.txt');
  assert.equal(links.signature, base + 'SHA256SUMS.txt.sig');
  assert.equal(Object.keys(links).length, 9);
});

test('preserve 3.10.10 and 3.10.11 downloads and require the zsync file from 3.10.12', () => {
  for (const tag of ['3.10.10', '3.10.11', '3.10.12', '3.11.0', '4.0.0']) {
    const list = assets.map(a => ({ ...a, name: a.name.replace('4.0.1', tag) }));
    const links = assets => releaseLinks({ tag_name: tag, assets });
    if (tag === '3.10.10') {
      const old = links(list.filter(a => !/AppImage|flatpak|cdx|txt\.sig/.test(a.name)));
      assert.equal(Object.keys(old).length, 5);
      assert.ok(old['linux-x64.tar.gz'].endsWith('3.10.10-linux-x64.tar.gz'));
      assert.equal(old.sbom, undefined);
      continue;
    }
    if (tag === '3.10.11') {
      list.pop(); // First AppImage release predates zsync and the new architecture suffix.
      assert.equal(links(list), undefined);
      const image = list.find(a => a.name.endsWith('.AppImage'));
      image.name = 'BuildFinch-3.10.11-linux-x64.AppImage';
      assert.ok(links(list)['x86_64.AppImage'].endsWith('/' + image.name));
    }
    assert.ok(links(list));
    for (const asset of list) {
      assert.equal(links(list.filter(a => a !== asset)), undefined);
      assert.equal(links([...list, asset]), undefined);
      assert.equal(links(list.map(a => a === asset ? { ...a, size: 0 } : a)), undefined);
    }
  }
});

test('download links reject another product with the same version', () => {
  const other = assets.map(a => ({ ...a, name: a.name.replace('BuildFinch-', 'OtherApp-') }));
  assert.equal(releaseLinks({ ...release, assets: other }), undefined);
});

test('keep the HTML fallback for invalid, incomplete or unpublished releases', () => {
  for (const patch of [
    { prerelease: true }, { draft: true }, { tag_name: '../bad' },
    { assets: assets.slice(1) }, { assets: assets.slice(0, -1) },
    { assets: [{ ...assets[0], size: 0 }, ...assets.slice(1)] },
    { assets: [{ ...assets[0], state: 'open' }, ...assets.slice(1)] }
  ]) assert.equal(releaseLinks({ ...release, ...patch }), undefined);
  assert.equal(html.match(/data-file="[^"]+" href="https:\/\/github.com\/michealmueller\/BuildFinch\/releases\/latest"/g).length, 6);
});

test('downloads page offers the same six packages and explains installer signature status', () => {
  const page = readFileSync(downloads, 'utf8');
  assert.match(html, /href="downloads\/">Downloads/);
  assert.match(page, /src="\.\.\/assets\/site\.js\?v=31012"/);
  assert.deepEqual([...page.matchAll(/data-file="([^"]+)" href="https:\/\/github.com\/michealmueller\/BuildFinch\/releases\/latest"/g)].map(match => match[1]), [...expected, 'checksums', 'signature', 'sbom']);
  for (const feature of ['Artifact inspector', 'File verification']) assert.ok(html.includes(feature));
  for (const label of ['CycloneDX JSON', 'SHA256SUMS.txt.sig', 'flatpak install', 'chmod +x']) assert.ok(page.includes(label));
  for (const content of [html, page, readFileSync(signing, 'utf8')]) {
    assert.match(content, /(?:lack|no)(?: Authenticode)? publisher signature/);
    assert.doesNotMatch(content, /subject to approval/i);
  }
});

const guides = new URL('docs/', home);
const articles = readdirSync(guides).filter(name => name.endsWith('.html')).map(name => new URL(name, guides));
test('only configured Pages builds include the browser tag on every page and guide', () => {
  const output = join(preview, 'configured');
  execFileSync('pwsh', ['-NoProfile', '-File', 'docs/build-guides.ps1',
    '-OutputDirectory', output, '-BrowserTag', 'fictional-tag'], { cwd: root });
  const site = pathToFileURL(join(output, 'site', 'index.html'));
  for (const page of [home, privacy, signing, downloads, ...articles]) {
    assert.doesNotMatch(readFileSync(page, 'utf8'), /monitoring\.js/);
    const built = new URL(page.href.slice(new URL('./', home).href.length), site);
    const markup = readFileSync(built, 'utf8');
    const tags = [...markup.matchAll(/<script defer src="([^"]+)" data-tag="fictional-tag"><\/script>/g)];
    assert.equal(tags.length, 1, built.href);
    assert.ok(tags[0].index < markup.indexOf('</head>'));
    assert.equal(new URL(tags[0][1], built).href, new URL('assets/monitoring.js', site).href);
    assert.match(markup, /<header>/);
    assert.match(markup, /<footer><div class="wrap">/);
  }
});

function analyticsPage(choice = null, { blocked = false, origin = 'https://michealmueller.github.io' } = {}) {
  const code = readFileSync(new URL('assets/monitoring.js', home), 'utf8');
  const key = 'BuildFinch.analytics.v1';
  const page = { choice, blocked, scripts: [], reloads: 0 };
  const document = {
    currentScript: { dataset: { tag: 'fictional-tag' } },
    createElement: type => ({ type, setAttribute() {} }),
    querySelector(selector) {
      assert.equal(selector, 'footer .wrap');
      return { append(button, status) { Object.assign(page, { button, status }); } };
    },
    head: { append: script => page.scripts.push(script.src) }
  };
  const window = { addEventListener: (name, handler) => { page[name] = handler; } };
  const localStorage = {
    getItem(name) { assert.equal(name, key); return page.choice; },
    setItem(name, value) {
      assert.equal(name, key);
      if (page.blocked) throw new Error('Storage unavailable');
      page.choice = value;
    }
  };
  const location = { origin, pathname: '/BuildFinch/docs/', reload: () => page.reloads++ };
  runInNewContext(code, { window, document, localStorage, location });
  return page;
}

test('production analytics start once by default and the footer remembers opt-outs', () => {
  const page = analyticsPage();
  page.pageshow({ persisted: true });
  assert.deepEqual(page.scripts, ['https://betterstack.net/b.js?t=fictional-tag']);
  assert.equal(page.button.textContent, 'Turn off analytics');
  page.button.onclick();
  assert.equal(page.choice, 'no');
  assert.equal(page.reloads, 1);
  const returning = analyticsPage(page.choice);
  assert.deepEqual(returning.scripts, []);
  assert.equal(returning.button.textContent, 'Turn on analytics');
  returning.button.onclick();
  assert.equal(returning.choice, 'yes');
  assert.equal(returning.scripts.length, 1);
  assert.equal(analyticsPage('yes').scripts.length, 1);
  assert.deepEqual(analyticsPage('yes', { origin: 'http://localhost' }).scripts, []);
});

test('other tabs and restored pages respect analytics changes', () => {
  const page = analyticsPage('no');
  page.choice = 'yes';
  page.storage({ key: 'BuildFinch.analytics.v1' });
  assert.equal(page.scripts.length, 1);
  page.choice = 'no';
  page.storage({ key: 'BuildFinch.analytics.v1' });
  assert.equal(page.reloads, 1);
  const restored = analyticsPage();
  restored.choice = 'no';
  restored.pageshow({ persisted: true });
  assert.equal(restored.reloads, 1);
});

test('blocked storage prevents first use and failed changes show the actual state', () => {
  const blocked = analyticsPage(null, { blocked: true });
  assert.deepEqual(blocked.scripts, []);
  assert.equal(blocked.status.hidden, false);
  blocked.button.onclick();
  assert.match(blocked.status.textContent, /still off/);
  const page = analyticsPage();
  page.blocked = true;
  page.button.onclick();
  assert.match(page.status.textContent, /still on/);
  assert.equal(page.reloads, 0);
});

test('every guide has a sidebar entry, a Wiki page and working screenshot references', () => {
  assert.match(html, /href="docs\/">Documentation/);
  const pages = readdirSync(new URL('wiki/', root)).filter(file => file.endsWith('.md'));
  assert.ok(pages.includes('_Sidebar.md'));
  assert.equal(articles.length, pages.length - 1);
  for (const file of pages) {
    const content = readFileSync(join(preview, 'wiki', file), 'utf8');
    for (const [, link] of content.matchAll(/\]\(([^)]+)\)/g)) {
      assert.equal(new URL(link).protocol, 'https:', link);
      const prefix = 'https://github.com/michealmueller/BuildFinch/wiki/';
      const images = 'https://raw.githubusercontent.com/wiki/michealmueller/BuildFinch/';
      if (link.startsWith(prefix)) assert.ok(pages.includes(link.slice(prefix.length) + '.md'), link);
      if (link.startsWith(images)) assert.ok(existsSync(join(preview, 'wiki', link.slice(images.length))), link);
    }
  }
  for (const article of articles) {
    const body = readFileSync(article, 'utf8');
    assert.equal(body.match(/aria-current="page"/g)?.length, 1, article.href);
    assert.match(body, /<h1\b/);
  }
});

test('documentation and website links only name retained BuildFinch releases', () => {
  const history = readFileSync(new URL('CHANGELOG.md', root), 'utf8');
  const versions = new Set([...history.matchAll(/^## (\d+\.\d+\.\d+)\b/gm)].map(m => m[1]));
  const project = readFileSync(new URL('src/BuildFinch/BuildFinch.csproj', root), 'utf8');
  for (const [, version] of project.matchAll(/<(?:PreviousRelease|Version)>([\d.]+)</g))
    assert.ok(versions.has(version), version);
  const pages = [home, privacy, signing, downloads, ...articles];
  for (const folder of ['', 'docs/', 'packaging/', 'wiki/']) {
    const dir = new URL(folder, root);
    for (const file of readdirSync(dir).filter(name => name.endsWith('.md')))
      pages.push(new URL(file, dir));
  }
  for (const page of pages) {
    const text = readFileSync(page, 'utf8');
    for (const [, ref] of text.matchAll(/github\.com\/michealmueller\/BuildFinch\/(?:releases\/(?:tag|download)|compare|tree|blob|archive\/refs\/tags)\/([\d.]+)/gi))
      for (const version of ref.split('...')) assert.ok(versions.has(version), page.href + ' ' + version);
  }
});

test('repository documentation links resolve', () => {
  for (const name of ['README.md', 'CHANGELOG.md', 'docs/ROADMAP.md', 'docs/WIKI.md']) {
    const page = new URL(name, root);
    for (const [, link] of readFileSync(page, 'utf8').replace(/`[^`\n]*`/g, '').matchAll(/\]\(([^)]+)\)/g)) {
      const target = new URL(link, page);
      if (target.protocol === 'https:') continue;
      const fragment = target.hash.slice(1);
      target.hash = '';
      assert.ok(target.href.startsWith(root.href) && existsSync(target), name + ' ' + link);
      if (fragment) {
        const headings = [...readFileSync(target, 'utf8').matchAll(/^#+ (.+)$/gm)]
          .map(([, title]) => title.toLowerCase().replace(/[^\w -]/g, '').replaceAll(' ', '-'));
        assert.ok(headings.includes(fragment), name + ' ' + link);
      }
    }
  }
});

test('privacy policy explains default sharing and both ways to turn it off', () => {
  const policy = readFileSync(privacy, 'utf8');
  assert.match(policy, /diagnostic sharing is on by default/i);
  assert.match(policy, /Turn off sharing/);
  assert.match(policy, /Settings → Share diagnostics with BuildFinch/);
  assert.match(policy, /Session-only mode disables sharing/);
});

test('public routes, fragments and assets resolve under the GitHub project path', () => {
  assert.match(html, /href="privacy\/">Privacy policy/);
  assert.match(readFileSync(privacy, 'utf8'), /<h1>Privacy policy<\/h1>/);
  assert.match(html, /href="signing\/">Code signing policy/);
  assert.match(html, /id="signing"/);
  assert.match(readFileSync(privacy, 'utf8'), /href="\.\.\/signing\/">Code signing policy/);
  assert.match(readFileSync(signing, 'utf8'), /<h1>Code signing policy<\/h1>/);
  for (const page of [home, privacy, signing, downloads, ...articles]) {
    const markup = readFileSync(page, 'utf8');
    assert.doesNotMatch(markup, /quantumops/i, page.href);
    for (const [, link] of markup.matchAll(/(?:href|src)="([^"]+)"/g)) {
      const path = new URL(link, page);
      if (path.protocol === 'https:') continue;
      const id = path.hash.slice(1);
      path.hash = '';
      const file = path.pathname.endsWith('/') ? new URL('index.html', path) : path;
      assert.ok(file.href.startsWith(new URL('./', home).href) && existsSync(file), link);
      if (id) assert.ok(readFileSync(file, 'utf8').includes('id="' + id + '"'), link);
    }
  }
});

test('recommend desktop installers while leaving Mac processor selection to the visitor', () => {
  assert.equal(desktopPlatform('Windows NT 10.0; Win64; x64').file, expected[0]);
  assert.equal(desktopPlatform('X11; Linux x86_64').file, expected[3]);
  assert.equal(desktopPlatform('Macintosh; Intel Mac OS X').name, 'macOS');
  assert.equal(desktopPlatform('Macintosh; Intel Mac OS X').file, undefined);
  assert.equal(desktopPlatform('Macintosh; Intel Mac OS X', 5), undefined);
  for (const ua of ['Android; Linux x86_64', 'iPhone', 'Linux armv8', 'CrOS', ''])
    assert.equal(desktopPlatform(ua), undefined);
});

test('Expo builds leads the tour and is selected by default', () => {
  const switches = [...html.matchAll(/aria-controls="([^"]+)" aria-pressed="(true|false)"/g)];
  assert.deepEqual(switches.map(m => m.slice(1)), [['builds', 'true'], ['operations', 'false']]);
  assert.ok(html.indexOf('id="builds"') < html.indexOf('id="operations"'));
});

test('monitoring previews link to guides and release links stay current', () => {
  const section = html.match(/<div class="tour" id="operations"[\s\S]*?<\/section>/)?.[0] ?? '';
  assert.match(html, /Monitoring &amp; Diagnostics<\/button>/);
  assert.deepEqual([...section.matchAll(/<\/span>(.*?)<\/button>/g)].map(m => m[1]), [
    'Operations Dashboard', 'Domain Health', 'Service Monitoring',
    'Incident Management', 'Reporting &amp; Analytics', 'Privacy Controls'
  ]);
  assert.equal(section.match(/href="docs\//g)?.length, 6);
  const page = readFileSync(downloads, 'utf8');
  assert.ok(page.includes('href="../#monitoring"'));
  for (const content of [html, page]) {
    assert.doesNotMatch(content, /whats-new|releases\/tag\/|3\.7\.4/);
    assert.ok(content.includes('releases/latest" data-version'));
  }
});

test('manual verification uses the updater public key and its SHA-256 fingerprint', () => {
  const pem = readFileSync(new URL('buildfinch.pem', signing));
  const der = createPublicKey(pem).export({ type: 'spki', format: 'der' });
  const pin = readFileSync(new URL('src/BuildFinch/Updates/actions-public-key.txt', root), 'utf8').trim();
  assert.equal(der.toString('base64'), pin);
  const guide = readFileSync(signing, 'utf8');
  assert.ok(guide.includes(createHash('sha256').update(der).digest('hex').toUpperCase()));
  assert.ok(guide.includes('openssl dgst -sha256 -verify buildfinch.pem -signature SHA256SUMS.txt.sig SHA256SUMS.txt'));
});

test('signing guidance identifies the release it covers', () => {
  const project = readFileSync(new URL('src/BuildFinch/BuildFinch.csproj', root), 'utf8');
  const version = project.match(/<Version>(\d+\.\d+\.\d+)<\/Version>/)[1];
  assert.ok(readFileSync(signing, 'utf8').includes('What’s signed in ' + version + '</h2>'));
});

test('both tours have unique previews and one initial selection each', () => {
  const views = [...html.matchAll(/aria-controls="(view-\d+)"/g)].map(match => match[1]);
  assert.equal(views.length, 13);
  assert.equal(new Set(views).size, views.length);
  assert.equal(html.match(/aria-pressed="true"/g).length, 1);
  assert.equal(html.match(/aria-expanded="true"/g).length, 2);
  for (const view of views) assert.ok(html.includes('id="' + view + '"'));
});

test('the Expo introduction links to the tour and an existing dashboard preview', () => {
  const hero = html.match(/<section class="hero wrap"[\s\S]*?<\/section>/)?.[0] ?? '';
  assert.match(hero, /<h1[^>]*>.*<span>Expo builds<\/span>/);
  assert.match(hero, /id="primary" href="downloads\/"/);
  assert.match(hero, /href="#demo"/);
  assert.match(hero, /href="signing\/"/);
  assert.match(hero, /Android build #84/);
  assert.match(hero, /APK ready to download/);
  assert.match(hero, /assets\/finch\.svg/);
  assert.doesNotMatch(hero, /glass\.png|q\.svg/);
  for (const page of [home, downloads])
    assert.ok(readFileSync(page, 'utf8').includes('./BuildFinch/BuildFinch'));
  assert.ok(readFileSync(privacy, 'utf8').includes('%LOCALAPPDATA%\\BuildFinch'));
  const image = html.match(/property="og:image" content="([^"]+)"/)?.[1];
  const base = 'https://michealmueller.github.io/BuildFinch/';
  assert.ok(image?.startsWith(base));
  assert.ok(existsSync(new URL(image.slice(base.length), home)));
});

test('feedback links point to available GitHub issue forms', () => {
  const readme = readFileSync(new URL('README.md', root), 'utf8');
  const link = 'https://github.com/michealmueller/BuildFinch/issues/new?template=';
  for (const form of ['bug.yml', 'feature.yml', 'feedback.yml']) {
    assert.ok(readme.includes(link + form));
    assert.ok(existsSync(new URL('.github/ISSUE_TEMPLATE/' + form, root)));
  }
  assert.ok(html.includes(link + 'feedback.yml'));
});

test('the README and homepage point to the same on-demand demo', () => {
  const readme = readFileSync(new URL('README.md', root), 'utf8');
  const section = html.match(/<section [^>]*id="demo"[\s\S]*?<\/section>/)?.[0] ?? '';
  const player = section.match(/<video\b[^>]*>/)?.[0] ?? '';
  assert.match(player, /\bcontrols\b/);
  assert.match(player, /\bplaysinline\b/);
  assert.match(player, /preload="none"/);
  assert.doesNotMatch(player, /\bautoplay\b/);
  assert.match(section, /demo transcript/);
  assert.match(section, /href="#features"/);
  const poster = player.match(/poster="([^"]+)"/)?.[1];
  const source = player.match(/src="([^"]+)"/)?.[1];
  for (const [url, path] of [[poster, 'assets/demo-poster.webp'], [source, 'assets/buildfinch-demo.mp4']]) {
    const bytes = readFileSync(new URL(path, home));
    const revision = createHash('sha256').update(bytes).digest('hex').slice(0, 8);
    assert.equal(url, path + '?v=' + revision);
  }
  assert.ok(section.includes('<img src="' + poster + '"'));
  assert.ok(section.includes('href="' + source + '" download'));
  assert.ok(section.includes('href="' + source + '">Watch the demo'));
  assert.ok(readme.includes('](pages/' + poster.split('?')[0] + ')](https://michealmueller.github.io/BuildFinch/#demo)'));
});
