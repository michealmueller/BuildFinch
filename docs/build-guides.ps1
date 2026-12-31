# Render the same Markdown into a Pages site and a GitHub Wiki checkout.
param([Parameter(Mandatory)][string]$OutputDirectory, [string]$BrowserTag)
$ErrorActionPreference = 'Stop'
if ($BrowserTag -and $BrowserTag -cnotmatch '\A[A-Za-z0-9_-]+\z') { throw 'Invalid Better Stack browser tag.' }
$root = Split-Path $PSScriptRoot
$source = Join-Path $root 'wiki'
$site = Join-Path $OutputDirectory 'site'
$wiki = Join-Path $OutputDirectory 'wiki'
$guides = Join-Path $site 'docs'
if ((Test-Path $site) -or (Test-Path $wiki)) { throw 'Choose an empty build directory.' }

$pages = Get-ChildItem $source -File -Filter '*.md'
$images = Get-ChildItem "$source/images" -File -Filter '*.png'
foreach ($item in Get-ChildItem $source -Recurse -Force) {
    if ($item.LinkType -or ($item.FullName -cne (Join-Path $source 'images') -and
        $item.FullName -cnotin $pages.FullName -and $item.FullName -cnotin $images.FullName)) {
        throw "Unexpected wiki content: $item"
    }
}
$sidebar = Get-Content "$source/_Sidebar.md" -Raw
foreach ($name in $pages.Name) {
    if ($name -ceq '_Sidebar.md') { continue }
    if ($name -cnotmatch '^[A-Z][A-Za-z0-9-]*\.md$' -or !$sidebar.Contains("]($name)")) {
        throw "Check page name and sidebar entry for $name"
    }
}
if ('Home.md' -cnotin $pages.Name) { throw 'Missing Home.md' }
if ($images.Name -cmatch '[^a-zA-Z0-9.-]') { throw 'Use simple screenshot names.' }

New-Item -ItemType Directory -Path $wiki | Out-Null
Copy-Item -LiteralPath "$root/pages" -Destination $site -Recurse
# Publish the same public key the desktop updater trusts.
$key = [Security.Cryptography.ECDsa]::Create()
try {
    $pin = [Convert]::FromBase64String((Get-Content "$root/src/BuildFinch/Updates/actions-public-key.txt" -Raw))
    $consumed = 0
    $key.ImportSubjectPublicKeyInfo($pin, [ref]$consumed)
    if ($consumed -ne $pin.Length -or $key.KeySize -ne 256) { throw 'Unexpected release public key.' }
    [IO.File]::WriteAllText("$site/signing/buildfinch.pem", $key.ExportSubjectPublicKeyInfoPem())
} finally { $key.Dispose() }
New-Item -ItemType Directory -Path $guides | Out-Null
Copy-Item "$source/images" $guides -Recurse
Copy-Item "$source/images" $wiki -Recurse

function Convert-GuideHtml([string]$markdown) {
    $markdown = $markdown.Replace('](Home.md)', '](index.html)') -creplace '\]\(([A-Za-z0-9-]+)\.md\)', ']($1.html)'
    (ConvertFrom-Markdown -InputObject $markdown).Html
}

$nav = Convert-GuideHtml $sidebar
foreach ($page in $pages) {
    $markdown = Get-Content -LiteralPath $page.FullName -Raw
    $published = $markdown -creplace '\]\(([A-Za-z0-9-]+)\.md\)', '](https://github.com/michealmueller/BuildFinch/wiki/$1)'
    $published = $published.Replace('](images/', '](https://raw.githubusercontent.com/wiki/michealmueller/BuildFinch/images/')
    Set-Content -LiteralPath "$wiki/$($page.Name)" -Value $published -NoNewline -Encoding utf8
    if ($page.Name -ceq '_Sidebar.md') { continue }
    if ($markdown -notmatch '^# ([^\r\n]+)') { throw "Missing title in $page" }
    $title = [Net.WebUtility]::HtmlEncode($Matches[1])
    $file = if ($page.BaseName -ceq 'Home') { 'index.html' } else { $page.BaseName + '.html' }
    $menu = $nav.Replace("href=""$file""", "aria-current=""page"" href=""$file""")
    $body = Convert-GuideHtml $markdown
    @"
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>$title · BuildFinch documentation</title>
  <link rel="icon" href="../assets/finch.svg">
  <link rel="stylesheet" href="../assets/site.css">
</head>
<body>
  <a class="skip" href="#guide">Skip to guide</a>
  <header><div class="bar wrap">
    <a class="brand" href="../"><img src="../assets/finch.svg" alt=""><span>Build<i>Finch</i></span></a>
    <a href="../downloads/">Downloads</a>
  </div></header>
  <main class="guides wrap">
    <aside><details open><summary>Documentation</summary><nav aria-label="Documentation">$menu</nav></details></aside>
    <script>if (matchMedia('(max-width: 800px)').matches) document.querySelector('aside details').open = false</script>
    <article class="policy" id="guide">$body</article>
  </main>
  <footer><div class="wrap">
    <a href="https://github.com/michealmueller/BuildFinch/wiki">GitHub Wiki</a>
    <a href="../privacy/">Privacy policy</a><a href="../signing/">Code signing policy</a>
  </div></footer>
</body>
</html>
"@ | Set-Content -LiteralPath "$guides/$file" -Encoding utf8
}

# Only the Pages build supplies a public browser tag. Keep previews and Wiki exports untouched.
if ($BrowserTag) {
    foreach ($file in Get-ChildItem $site -Recurse -File -Filter '*.html') {
        $path = [IO.Path]::GetRelativePath($file.DirectoryName, "$site/assets/monitoring.js").Replace('\', '/')
        $script = "  <script defer src=""$path"" data-tag=""$BrowserTag""></script>"
        $html = Get-Content -LiteralPath $file.FullName -Raw
        $html.Replace('</head>', "$script`n</head>") | Set-Content -LiteralPath $file.FullName -Encoding utf8 -NoNewline
    }
}
