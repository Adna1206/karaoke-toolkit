// /releases/latest excludes prereleases. Match both Windows downloads to one tag.
const repository = "Adna1206/karaoke-toolkit";
const project = "https://github.com/" + repository;
const byId = id => document.getElementById(id);

async function showRelease() {
  const response = await fetch(`https://api.github.com/repos/${repository}/releases?per_page=10`);
  if (!response.ok) return;

  const releases = await response.json();
  releases.sort((a, b) => Date.parse(b.published_at) - Date.parse(a.published_at));
  for (const release of releases) {
    const tag = release.tag_name;
    if (release.draft || !release.published_at || !/^v\d{4}\.\d{1,2}\.\d+$/.test(tag)) continue;

    const version = tag.slice(1);
    const asset = name => release.assets.find(a => a.name === name && a.state === "uploaded");
    const installer = asset(`KaraokeToolkit-win-Setup-${version}.exe`);
    const source = asset(`KaraokeToolkit-${version}-windows-third-party-sources.zip`);
    if (!installer || !source) continue;

    const url = file => `${project}/releases/download/${tag}/${file.name}`;
    const notes = `${project}/releases/tag/${tag}`;
    byId("version").textContent = tag + (release.prerelease ? " · Pre-release" : " · Release");
    const badge = document.querySelector(".version");
    badge.href = notes;
    badge.setAttribute("aria-label", byId("version").textContent + " notes");
    byId("download").href = url(installer);
    byId("size").textContent = Math.round(installer.size / 1e6) + " MB";

    byId("notes").href = notes;
    byId("notes").textContent = tag + " release notes";
    byId("code").href = `${project}/tree/${tag}`;
    byId("third-party").href = url(source);
    byId("third-party").textContent = `Third-party source code (ZIP, ${Math.round(source.size / 1e6)} MB)`;
    byId("components").href = `${project}/blob/${tag}/docs/distribution/source-availability.md`;
    const checksums = asset("Windows-release-SHA256SUMS.txt");
    if (checksums) {
      byId("checksums").href = url(checksums);
      byId("checksums").hidden = false;
    } else {
      byId("sources").textContent = "Source code";
      byId("release-title").textContent = "Source code";
    }
    byId("fallback").href = notes;
    const dialog = byId("release");
    if (dialog.showModal) {
      byId("sources").addEventListener("click", () => dialog.showModal());
      byId("sources").hidden = false;
      byId("fallback").hidden = true;
    }
    return;
  }
}

showRelease().catch(() => {
  // The static links still open GitHub Releases if the API is unavailable.
});
