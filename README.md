# Sahulat Ghar Tak CMS

Orchard Core 3.0.1 headless CMS for the Sahulat Ghar Tak website (`coditiumsolutions/SahulatServices`).

The setup recipe is `Recipes/sahulat-headless.recipe.json` (name: **Sahulat Headless**). It defines the `Page` type, seeds About (`about`) and Privacy (`privacy-policy`), and creates the `main-menu`, `about-menu`, and `privacy-policy-menu` aliases. The OpenID client id is `sahulat-mvc-headless`. No client secret is stored in this repository.

Deploy steps, nginx, systemd, backups, and the live site's `Cms:BaseUrl` / `Cms:ClientSecret` settings are in [docs/DEPLOY.md](docs/DEPLOY.md).

The app listens on `http://127.0.0.1:5081` unless `ASPNETCORE_URLS` or the Kestrel endpoint is changed. `App_Data` is gitignored and must be kept across deploys.
