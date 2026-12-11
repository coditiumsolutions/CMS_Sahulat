# Sahulat Ghar Tak CMS

Orchard Core 3.0.1 headless CMS for the Sahulat Ghar Tak website (`coditiumsolutions/SahulatServices`).

The setup recipe is `Recipes/sahulat-headless.recipe.json` (name: **Sahulat Headless**). It defines the `Page` type, seeds About (`about`) and Privacy (`privacy-policy`), and creates the `main-menu`, `about-menu`, and `privacy-policy-menu` aliases. The OpenID client id is `sahulat-mvc-headless`. No client secret is stored in this repository.

Deploy steps, nginx, systemd, backups, and the live site's `Cms:BaseUrl` / `Cms:ClientSecret` settings are in [docs/DEPLOY.md](docs/DEPLOY.md).

The app listens on `http://127.0.0.1:5081` unless `ASPNETCORE_URLS` or the Kestrel endpoint is changed. `App_Data` is gitignored and must be kept across deploys.

## Live deployment

- Admin: `https://cms.sahulatghartak.com/Admin`. nginx terminates TLS (Let's Encrypt, auto-renewed) and proxies to `127.0.0.1:5004` on the GCP VM `coditium-vm`. The site file is `/etc/nginx/sites-available/cms.sahulatghartak.com`.
- Deploy: push or merge to `main`, then run the **Deploy Sahulat CMS to GCP** workflow by hand in GitHub Actions. It never runs on push. It rsyncs the publish output to `/var/www/sahulat-cms` (owner `coditiums`), keeps `App_Data/`, and restarts `sahulat-cms`.
- Content (pages, menus, media) lives in the SQLite database under `App_Data` on the server, not in git. The recipe only seeds a fresh install. Edit live content in the admin. Back up the database to `/var/backups/` before bulk changes.
- Server secrets live only in `/etc/sahulat-cms.env` (root, mode 600): the OpenID client secret (`Sahulat__OpenIdClientSecret`) and the cache webhook URL and secret (`Sahulat__CacheWebhook__Url`, `Sahulat__CacheWebhook__Secret`). The website's matching values are in its server-only `appsettings.Production.json` (`Cms:ClientSecret`, `Cms:WebhookSecret`).
- Admin login: kept in the git-ignored `.env` at the repo root on the developer machine. Never commit it or paste it into chat or logs.
- Instant edits: publishing, unpublishing, or deleting content calls `https://www.sahulatghartak.com/cms-hooks/cache-purge`, which clears the website's CMS cache at once. The website's 1-minute cache is the fallback. See [docs/DEPLOY.md](docs/DEPLOY.md) section 11.
- Local development of the website uses this live CMS. See `AGENTS.md` in the website repo.
