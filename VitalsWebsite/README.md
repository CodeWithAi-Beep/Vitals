# Vitals Website

Responsive marketing website for Vitals 1.9.0.

The desktop experience uses switchable Overview, Features, System Pulse, Gaming, and Safety panels instead of one long scrolling page. Smaller screens keep the same panel navigation and allow content to flow naturally for readability.

## Run locally

```powershell
npm install
npm run dev
```

## Production preview

```powershell
npm run build
npm run preview
```

The Vitals 1.9.0 installer is bundled in `public/assets` and copied to `dist/assets` during the production build.

Open the site through the local preview URL (normally `http://localhost:4173`) rather than opening `index.html` directly; browsers block JavaScript modules when an HTML file is opened from `file://`.

## Publish for free with GitHub Pages

The repository-root workflow at `/.github/workflows/pages.yml` builds this project from `VitalsWebsite/` and deploys its `dist` output whenever website files are pushed to `main`.

In the repository, open **Settings → Pages** and set the source to **GitHub Actions**. The published address appears there after the workflow completes.

The website's Vitals 1.9.0 setup file is included in `public/assets`; it will be published with the site. The executable is about 61 MB, so it remains below GitHub's 100 MB per-file limit.
