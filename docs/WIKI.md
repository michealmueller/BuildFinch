# Publishing the user guide

Edit Markdown in [wiki/](../wiki/) on a feature branch. Give each page one level-one heading, use names such as `Getting-Started.md` and add a link in [_Sidebar.md](../wiki/_Sidebar.md). Use inline links like `[Settings](Settings.md)` and `![Descriptive text](images/Home.png)`. Use fictional data in screenshots and check for personal paths and identifiers.

## Preview and validate

Run `node --test tests/site.test.mjs` from the repository root with Node 24 and PowerShell 7. The tests build a temporary copy, check internal links, screenshots and sidebar coverage, and validate the Wiki links. External URLs are checked for syntax only.

For a persistent preview, run `./docs/build-guides.ps1 -OutputDirectory dist/guides-preview` in PowerShell 7 with an unused directory. Open `dist/guides-preview/site/docs/index.html`. The adjacent `wiki` folder contains the generated Markdown for GitHub. Run `bash tests/wiki-sync.sh` on Linux or `sh tests/wiki-sync.sh` with Git for Windows to exercise sync against a temporary local repository.

## Publication

The Pages workflow reads the public Better Stack JavaScript tag from the GitHub Actions repository variable `BETTERSTACK_JS_TAG_TOKEN`. Leave it empty to publish without monitoring. Never use a desktop ingestion token or API key here. The browser loads Better Stack only on the production site by default. Existing opt-outs are respected. If browser storage is unavailable on a first visit, analytics stay off.

Keep only **Record website analytics** and **Record web vitals** enabled in the BuildFinch frontend settings. The dashboard controls collection remotely. Review the website privacy policy and footer controls before changing these settings. To verify a deployment, open the live site in a fresh browser profile, navigate to a guide and check for page views in Better Stack. Choose **Turn off analytics** in the footer and check that the reloaded page makes no Better Stack requests. Confirm the opt-out persists across pages and **Turn on analytics** restores collection.

The source of truth is the reviewed main branch. The Pages workflow builds the website with the guides at [Documentation](https://michealmueller.github.io/BuildFinch/docs/). Sync Wiki publishes the same guides to the [GitHub Wiki](https://github.com/michealmueller/BuildFinch/wiki) using the job's temporary token. The Wiki is a complete mirror. Rename or remove pages through pull requests. Direct edits to the Wiki are not imported.

Use **Actions → Sync Wiki → Run workflow** on main to retry. The first sync replaces the initial Home page. Later runs stop if the Wiki was edited outside the workflow. Review those changes and reconcile them into the source before updating the trusted starting commit in the workflow through review. Never force-push. If the Wiki is missing, check that Wikis are enabled and that GitHub has an initial Home page. For permission errors, check repository and organization Actions permissions for contents write access.
