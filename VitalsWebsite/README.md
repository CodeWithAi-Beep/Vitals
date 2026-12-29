# Vitals Website

Responsive marketing website for Vitals 2.0.0.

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

The Vitals 2.0.0 installer is bundled in `public/assets` and copied to `dist/assets` during the production build.

Open the site through the local preview URL (normally `http://localhost:4173`) rather than opening `index.html` directly; browsers block JavaScript modules when an HTML file is opened from `file://`.

## Publish with GitHub Pages

This site is published from the `VitalsWebsite/` folder of the main Vitals repository. The root `.github/workflows/pages.yml` workflow builds the site on every push to `main` that touches `VitalsWebsite/**` and deploys `dist` to GitHub Pages.

- Site source: `VitalsWebsite/`
- Workflow: `.github/workflows/pages.yml`
- Live address: `https://codewithai-beep.github.io/Vitals/`

The Vitals 2.0.0 setup file is included in `public/assets` and published with the site. The executable is about 61 MB, so it remains below GitHub's 100 MB per-file limit.
