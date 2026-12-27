// Run with Node.js 22.7+ using node --test tests/site.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, existsSync } from 'node:fs';
import { desktopPlatform, releaseLinks } from '../pages/assets/site.js';

const home = new URL('../pages/index.html', import.meta.url);
const privacy = new URL('privacy/index.html', home);
const signing = new URL('signing/index.html', home);
const downloads = new URL('downloads/index.html', home);
const html = readFileSync(home, 'utf8');
const files = [...html.matchAll(/data-file="([^"]+)"/g)].map(match => match[1]);
const expected = ['win-x64.msi', 'osx-arm64.pkg', 'osx-x64.pkg', 'linux-x64.tar.gz'];
const names = [...expected.map(file => 'QuantumOps-4.0.1-' + file), 'SHA256SUMS.txt', 'updates.json', 'updates.json.sig'];
const assets = names.map(name => ({ name, size: 123, state: 'uploaded', browser_download_url: 'https://example.org' }));
const release = { tag_name: '4.0.1', assets };

test('four desktop downloads follow the stable release on the project origin', () => {
  assert.deepEqual(files, expected);
  assert.deepEqual(releaseLinks(release, files), expected.map(file =>
    'https://github.com/michealmueller/qops/releases/download/4.0.1/QuantumOps-4.0.1-' + file));
});

test('keep the HTML fallback for invalid, incomplete or unpublished releases', () => {
  for (const patch of [
    { prerelease: true }, { draft: true }, { tag_name: '../bad' },
    { assets: assets.slice(1) }, { assets: assets.slice(0, -1) },
    { assets: [{ ...assets[0], size: 0 }, ...assets.slice(1)] },
    { assets: [{ ...assets[0], state: 'open' }, ...assets.slice(1)] }
  ]) assert.equal(releaseLinks({ ...release, ...patch }, files), undefined);
  assert.equal(html.match(/data-file="[^"]+" href="https:\/\/github.com\/michealmueller\/qops\/releases\/latest"/g).length, 4);
});

test('downloads page offers the same four packages and discloses planned signing', () => {
  const page = readFileSync(downloads, 'utf8');
  assert.match(html, /href="downloads\/">Downloads/);
  assert.match(page, /src="\.\.\/assets\/site\.js"/);
  assert.deepEqual([...page.matchAll(/data-file="([^"]+)" href="https:\/\/github.com\/michealmueller\/qops\/releases\/latest"/g)].map(match => match[1]), expected);
  for (const content of [html, page, readFileSync(signing, 'utf8')]) {
    assert.match(content, /SignPath Foundation.*subject to approval/);
  }
});

test('public routes, fragments and assets resolve under the GitHub project path', () => {
  assert.match(html, /href="privacy\/">Privacy policy/);
  assert.match(readFileSync(privacy, 'utf8'), /<h1>Privacy policy<\/h1>/);
  assert.match(html, /href="signing\/">Code signing policy/);
  assert.match(html, /id="signing"/);
  assert.match(readFileSync(privacy, 'utf8'), /href="\.\.\/signing\/">Code signing policy/);
  assert.match(readFileSync(signing, 'utf8'), /<h1>Code signing policy<\/h1>/);
  for (const page of [home, privacy, signing, downloads]) {
    for (const [, link] of readFileSync(page, 'utf8').matchAll(/(?:href|src)="([^"]+)"/g)) {
      if (link.startsWith('https://')) continue;
      const path = new URL(link, page);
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

test('each feature opens its own preview with one initial selection', () => {
  const views = [...html.matchAll(/aria-controls="(view-\d+)"/g)].map(match => match[1]);
  assert.equal(new Set(views).size, 8);
  assert.equal(html.match(/aria-expanded="true"/g).length, 1);
  for (const view of views) assert.ok(html.includes('id="' + view + '"'));
});
