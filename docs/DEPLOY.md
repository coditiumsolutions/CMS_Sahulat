# Deploy Sahulat Ghar Tak CMS

Orchard Core 3.0.1 (`net10.0`) headless CMS for the live site in `coditiumsolutions/SahulatServices`. The CMS is not public by itself. nginx terminates TLS and the process listens on HTTP localhost.

Default port: **5081** (`http://127.0.0.1:5081`). The existing API on the same VM uses 5300. Change the port in all of these places together: `ASPNETCORE_URLS`, the Kestrel URL, the systemd unit, and the nginx `proxy_pass`.

## What the website expects

The MVC site (`HomeServicesPortal`) already calls this CMS. Nothing in that repository has to change for the shapes below. Configuration on the server does.

| Setting | Value |
| --- | --- |
| GraphQL | `POST /api/graphql` with `Authorization: Bearer <token>` and body `{ "query": "..." }` |
| Token | `POST /connect/token` as `application/x-www-form-urlencoded` |
| Grant | `grant_type=client_credentials`, `client_id=sahulat-mvc-headless`, `client_secret=<secret>` |
| Scope | none. The site does not send a `scope` parameter. Do not require one. |
| Page query | content type `Page`, fields below |
| Menus | content type `Menu`, looked up by alias |
| Media | public files at `/media/{path}` (no auth). The site proxies `GET /media/**` to `{BaseUrl}/media/{path}` |

Page query the site sends (it then picks the item whose `path` matches, for example `about` or `privacy-policy`):

```graphql
{
  page(status: PUBLISHED) {
    contentItemId
    displayText
    path
    shortDescription
    htmlBody { html }
    seoMeta { pageTitle metaDescription }
  }
}
```

Menu query (`main-menu`, and `{page}-menu` such as `about-menu` and `privacy-policy-menu`):

```graphql
{
  menu(status: PUBLISHED, where: { alias: { alias: "main-menu" } }) {
    displayText
    alias { alias }
    menuItemsList {
      menuItems {
        ... on LinkMenuItem {
          displayText
          linkMenuItem { url }
        }
      }
    }
  }
}
```

`path` is the Autoroute path without a leading slash. `shortDescription` is a text field. `htmlBody.html` is the HTML body. Empty HTML is treated as a missing page by the site. The HTML sanitizer keeps `id` and `class`, so page-menu links such as `/about#story` still match headings. Media URLs inside HTML may be root-relative (`/media/folder/file.jpg`) or absolute on the CMS host. The site rewrites the CMS origin and `~/media/...` onto its own `/media` proxy. The proxy allows image, audio, video, and pdf extensions only, and it drops query strings.

Dedicated website routes that read the CMS: `/about` (path `about`) and `/privacy-policy` (path `privacy-policy`). Other published autoroutes are served by the site's catch-all. `terms-and-conditions` and `delete-account` stay on the MVC app and are not seeded here.

## 1. Runtime on the Ubuntu 22.04 VM

The VM is an e2-medium (4 GB RAM) that already runs the .NET 8 site and nginx. Install the ASP.NET Core 10 runtime beside it. Do not remove the .NET 8 runtime.

```bash
dotnet --list-runtimes
# If the Microsoft package feed is not installed yet:
wget -q https://packages.microsoft.com/config/ubuntu/22.04/packages-microsoft-prod.deb -O /tmp/packages-microsoft-prod.deb
sudo dpkg -i /tmp/packages-microsoft-prod.deb
sudo apt-get update
sudo apt-get install -y aspnetcore-runtime-10.0
dotnet --list-runtimes   # both Microsoft.AspNetCore.App 8.x and 10.x
```

Publish is framework-dependent (no `--self-contained`). The server needs the shared ASP.NET Core 10 runtime, not the SDK.

## 2. Layout

```text
/var/www/sahulat-cms/          # WorkingDirectory and publish output
/var/www/sahulat-cms/App_Data/ # SQLite, media, data-protection keys, logs
/etc/sahulat-cms.env           # secrets, mode 600, not in git
/etc/systemd/system/sahulat-cms.service
/etc/nginx/sites-available/sahulat-cms
```

`App_Data` is the Orchard application data folder (content root). It holds:

- `App_Data/Sites/Default/` tenant shell settings and the SQLite database (`OrchardCore.db` when the connection string is empty)
- media files the `/media` module serves
- data-protection keys used to encrypt OpenID access tokens
- NLog files under `App_Data/**/logs/` (`orchard-log-YYYY-MM-DD.log`). The internal NLog log is `App_Data/logs/internal-nlog.txt`

Deploys must never delete `App_Data`. The GitHub Actions workflow rsyncs with `--delete` but excludes `App_Data/`. Do not add `--delete-excluded`. A manual `rm -rf /var/www/sahulat-cms` would destroy the database and media. Replace only the published binaries.

Create the directory once, as the same user the API service uses:

```bash
sudo mkdir -p /var/www/sahulat-cms
sudo chown coditiumsolutions:coditiumsolutions /var/www/sahulat-cms
```

## 3. Publish and copy

On a build machine (or in GitHub Actions):

```bash
dotnet publish SahulatGharTakCMS.csproj -c Release -o ./publish --no-self-contained
```

Copy `./publish/` to `/var/www/sahulat-cms/`, excluding `App_Data/` and `appsettings.Production.json` if that file exists only on the server. `appsettings.json` in source has no secrets and may be overwritten on each deploy.

`ASPNETCORE_URLS` is the listen address. The process defaults to `http://127.0.0.1:5081` when that variable and `Kestrel:Endpoints` are both unset. Do not also set `Kestrel:Endpoints` in appsettings: those endpoints replace `ASPNETCORE_URLS`. Quote values that contain spaces in `/etc/sahulat-cms.env` (`SiteName`, `RecipeName`).

## 4. systemd

Unit file: `deploy/sahulat-cms.service`. It sets:

```ini
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=ASPNETCORE_URLS=http://127.0.0.1:5081
EnvironmentFile=-/etc/sahulat-cms.env
```

The leading `-` on `EnvironmentFile` makes the file optional so the unit still starts when you use the setup screen instead of AutoSetup.

```bash
sudo cp deploy/sahulat-cms.service /etc/systemd/system/sahulat-cms.service
sudo systemctl daemon-reload
sudo systemctl enable sahulat-cms
sudo systemctl start sahulat-cms
sudo systemctl status sahulat-cms
```

Logs: `journalctl -u sahulat-cms -f` and the NLog files under `App_Data`.

## 5. First-time setup

Two ways. Use one. The recipe name on the setup screen is **Sahulat Headless**.

### Setup screen

1. Start the service with no AutoSetup password configured.
2. Browse to the admin through an SSH tunnel or, once DNS exists, `https://cms.sahulatghartak.com`.
3. Choose **Sahulat Ghar Tak headless**, SQLite, and an empty connection string (the database file stays under `App_Data`).
4. Set the admin user and a real password. Do not reuse a password from this repository. There isn't one.

The recipe enables Contents, Autoroute, Html, Title, Content Fields, Menu, Alias, Media, SEO, GraphQL, OpenID server and token validation, and TheAdmin. It creates the `Page` type, publishes About and Privacy, and creates `main-menu`, `about-menu`, and `privacy-policy-menu`.

It does **not** put a client secret in the database unless `Sahulat__OpenIdClientSecret` is set in the process environment before setup. If it is empty, setup still finishes and logs that the OpenID client was skipped.

### AutoSetup (optional)

`OrchardCore.AutoSetup` is registered for the setup shell. It runs on the first request when configuration is complete. Copy `deploy/sahulat-cms.env.example` to `/etc/sahulat-cms.env`, fill `AdminPassword` and optionally `Sahulat__OpenIdClientSecret`, `chmod 600`, and restart. Keys match `appsettings.Production.example.json`:

```text
OrchardCore__OrchardCore_AutoSetup__Tenants__0__AdminPassword=<real password>
OrchardCore__OrchardCore_AutoSetup__Tenants__0__DatabaseProvider=Sqlite
OrchardCore__OrchardCore_AutoSetup__Tenants__0__RecipeName=Sahulat Headless
Sahulat__OpenIdClientSecret=<same value the website will use>
```

Leave `DatabaseConnectionString` empty for the default SQLite file. An empty admin password fails validation and AutoSetup will not install; the setup screen stays available. After the tenant exists, further boots ignore AutoSetup. You can remove the password from the env file after that.

Do not commit `/etc/sahulat-cms.env` or `appsettings.Production.json`. The example files use empty secret fields on purpose.

## 6. OpenID client secret

Client id: `sahulat-mvc-headless`. Flow: client credentials only. Role: `HeadlessClient` (permissions `ExecuteGraphQL`, `ViewContent`, `ViewOwnContent`). No scopes.

**Admin UI** (no secret on disk in the app's config):

1. Sign in at `/Admin`.
2. Security → OpenID Connect → Management → Applications.
3. Add, or edit `sahulat-mvc-headless` if the recipe already created it.
4. Type: Confidential. Consent: Implicit. Allow Client Credentials Flow. Token endpoint only.
5. Role: `HeadlessClient`.
6. Set a long random client secret (32+ bytes). Put the same value in the website's `Cms:ClientSecret` (user secrets, environment, or the server-only appsettings). Never commit it.

**Recipe parameter** (secret comes from the environment, still not from git):

1. Put the secret in `Sahulat__OpenIdClientSecret` (systemd env file) and restart so the process can see it.
2. If you do this before the first setup, the Sahulat Headless recipe creates the client during setup.
3. If the site already exists, open Configuration → Recipes and run **Sahulat OpenID Client**. That recipe only refreshes the role and the client. It reads `parameters('OpenIdClientSecret')`, which the app fills from `Sahulat:OpenIdClientSecret`.

The server settings recipe step enables the token endpoint at `/connect/token` and the client credentials grant. Validation is local to the Default tenant (no separate authority URL).

### Reverse proxy, issuer, and HTTP

Orchard Core 3.0.1 turns off OpenIddict's transport-security requirement in `OpenIdServerConfiguration` (`DisableTransportSecurityRequirement = true`). There is no admin checkbox for it. `/connect/token` on `http://127.0.0.1:5081` is accepted. Do not enable the Orchard HTTPS feature and do not turn on ASP.NET Core HTTPS redirection: both would redirect the website's HTTP calls and nginx's HTTP proxy to a TLS port this process does not listen on. TLS stops at nginx.

The app calls `UseForwardedHeaders` for `X-Forwarded-For`, `X-Forwarded-Proto`, and `X-Forwarded-Host`, and it trusts only loopback (`127.0.0.1` and `::1`), one hop. nginx on this VM must send those headers (see `deploy/nginx-cms.sahulatghartak.com.conf`).

The OpenID server **Authority** is left empty, so the issuer follows the request host:

- The website calling `http://127.0.0.1:5081` gets tokens issued for that host.
- A browser session through nginx, with forwarded proto and host, sees `https://cms.sahulatghartak.com`.

Local token validation accepts an issuer whose host maps to the Default tenant, so a token taken from `127.0.0.1` still validates on that same site, and a token taken through the public host validates there too. The website uses one `Cms:BaseUrl` for both the token and GraphQL calls, so the two stay on the same host.

When the public name is the one you want on tokens, set the authority in the admin under Security → OpenID Connect → Server to `https://cms.sahulatghartak.com` (no path, query, or fragment). Leave the validation tenant as Default if the token is checked by this same app, or set the validation authority to the same URL. Do this only after the certificate exists. Setting the authority does not by itself make HTTP token calls fail; Orchard still disables the HTTPS-only check.

## 7. nginx and the certificate

Install the site from `deploy/nginx-cms.sahulatghartak.com.conf` only after the DNS `A` record for `cms.sahulatghartak.com` points at this VM. Until then, skip certbot and use `http://127.0.0.1:5081` from the website on the same machine.

```bash
sudo cp deploy/nginx-cms.sahulatghartak.com.conf /etc/nginx/sites-available/sahulat-cms
sudo ln -s /etc/nginx/sites-available/sahulat-cms /etc/nginx/sites-enabled/sahulat-cms
sudo nginx -t && sudo systemctl reload nginx
sudo certbot --nginx -d cms.sahulatghartak.com --redirect
```

Certbot edits the server block to listen on 443 and redirect HTTP. The `proxy_pass` stays on `http://127.0.0.1:5081`. Keep the three `X-Forwarded-*` headers. `client_max_body_size 64M` is there so media uploads from the admin are not rejected by nginx.

## 8. Point the live site at the CMS

On the website VM (same machine), set configuration that is **not** committed in SahulatServices:

```json
"Cms": {
  "BaseUrl": "http://127.0.0.1:5081",
  "ClientSecret": "<the secret from step 6>"
}
```

`ClientId` already defaults to `sahulat-mvc-headless`. `GraphQLPath` defaults to `/api/graphql`. `TokenPath` defaults to `/connect/token`. `MainMenuAlias` defaults to `main-menu`.

Until `cms.sahulatghartak.com` has DNS and a certificate, keep `BaseUrl` on `http://127.0.0.1:5081`. An empty `BaseUrl` disables the CMS in Production (Development would fall back to `https://localhost:5001`, which this app does not serve).

After the certificate exists you may switch `BaseUrl` to `https://cms.sahulatghartak.com`.

### HTTP, the media proxy, and OpenID

- **OpenID over HTTP.** Safe on this deployment because the token endpoint is bound to localhost and Orchard does not require HTTPS for the token endpoint. The access token is only sent back to the same CMS as a bearer token. Do not publish port 5081 on the VPC firewall.
- **Media proxy.** The website's production `HttpClient` validates TLS certificates. The Development-only certificate bypass does not apply in Production. `http://127.0.0.1:5081/media/...` has no TLS and works. `https://cms.sahulatghartak.com/media/...` works after certbot. `https://localhost:...` with the ASP.NET development certificate fails in Production and is not a supported `BaseUrl` here.
- **Issuer mix.** Keep the website on a single `BaseUrl`. A token is validated by this CMS for issuers that belong to the Default tenant. If you later set a fixed Authority, issue and call the API through that same public origin, or leave Authority empty while the website still uses `127.0.0.1`.

No change to the website's GraphQL documents, menu aliases, or `/media` proxy code is required.

## 9. Backups

Stop the service so SQLite is not mid-write, then archive `App_Data`:

```bash
sudo systemctl stop sahulat-cms
sudo tar -C /var/www/sahulat-cms -czf /var/backups/sahulat-cms-appdata-$(date -u +%Y%m%dT%H%M%SZ).tar.gz App_Data
sudo systemctl start sahulat-cms
```

Restore by stopping the service, extracting `App_Data` back to `/var/www/sahulat-cms`, fixing ownership (`coditiumsolutions`), and starting again. Restoring `App_Data` without the matching data-protection keys invalidates existing OpenID tokens; the website will request a new token on its next call. Losing `App_Data` loses content, media, and users.

Take a copy before the first deploy that uses `--delete`, and on a schedule. Four gigabytes of RAM is enough for this SQLite site plus the existing .NET 8 app; do not run a second database engine for the CMS.

## 10. GitHub Actions (manual)

`.github/workflows/deploy.yml` runs only on `workflow_dispatch`. It does not run on push. It publishes with the .NET 10 SDK, rsyncs to the VM, and restarts `sahulat-cms`.

Repository secrets (Settings → Secrets and variables → Actions):

| Secret | Purpose |
| --- | --- |
| `GCP_VM_HOST` | VM external IP or DNS |
| `GCP_VM_USER` | SSH user (`coditiumsolutions`) |
| `GCP_VM_SSH_KEY` | Private key that can SSH to the VM |
| `GCP_APP_PATH` | `/var/www/sahulat-cms` |

The workflow does not receive the OpenID secret, the cache webhook secret, or the admin password. Those stay in `/etc/sahulat-cms.env`. The webhook secret is not written to the database.

## 11. Website cache webhook

Publishing, unpublishing, or removing a content item tells the website to drop its cached pages and menus. Menu items are content items, so editing `main-menu` (and the page menus) is included. Draft saves are not. The call is one `POST` to the configured URL with header `X-Cms-Webhook-Secret` and `Content-Type: application/json`. The body is `{ "contentType", "contentItemId", "event", "count" }`. `event` is `published`, `unpublished`, or `removed`. A one-second quiet period collapses a burst into that one call, and the body describes the most recent item (`count` is how many changes were folded in; the website ignores it). The timeout is three seconds. A failed call is a warning in the log and does not roll back the content. The secret is not logged.

The call is skipped when `Sahulat:CacheWebhook:Url` or `Sahulat:CacheWebhook:Secret` is empty.

Set both in `/etc/sahulat-cms.env` (root:root, mode 600). Do not commit them. `deploy/sahulat-cms.env.example` lists the keys with empty values.

```text
Sahulat__CacheWebhook__Url=https://www.sahulatghartak.com/cms-hooks/cache-purge
Sahulat__CacheWebhook__Secret=<the value the website expects>
```

`Sahulat__CacheWebhook__Url` maps to `Sahulat:CacheWebhook:Url`. `Sahulat__CacheWebhook__Secret` maps to `Sahulat:CacheWebhook:Secret`. The path is part of the URL, so a small change on the website does not need a CMS rebuild.

Then restart the CMS so the process reads the file:

```bash
sudo systemctl restart sahulat-cms
```

Use the public website URL. The website listens on `127.0.0.1:5003`, but its `AllowedHosts` setting answers `400` to a request whose `Host` header is `127.0.0.1`, and the CMS does not override `Host`. Through nginx it answers `204` when the header matches and `401` when it does not.

## Queries exercised locally

After AutoSetup against SQLite, a client-credentials token with no scope, and `POST /api/graphql`:

```graphql
{
  page(status: PUBLISHED) {
    contentItemId
    displayText
    path
    shortDescription
    htmlBody { html }
    seoMeta { pageTitle metaDescription }
  }
}
```

```graphql
{
  menu(status: PUBLISHED, where: { alias: { alias: "main-menu" } }) {
    displayText
    alias { alias }
    menuItemsList {
      menuItems {
        ... on LinkMenuItem {
          displayText
          linkMenuItem { url }
        }
      }
    }
  }
}
```

The same menu query with `about-menu` and `privacy-policy-menu`. Seeded paths: `about`, `privacy-policy`.
