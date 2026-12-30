# Domain and email

> Feature: [Domain and email](../../features.md#domain-and-email).
> Last updated: 2026-12-30 (`www.svnasha.com` is the site's address; earlier: 2026-12-15). The addresses the site answers on, the DNS that serves them, and how mail is sent. Operations (the two-stage deploys, validation tokens, DNS what-if): [deploy runbook](../../guides/deploy.md). SEO, canonical addresses, headers and the content security policy: [site-plumbing](site-plumbing.md).

Code: `Infra/modules/{dnsCname,dnsApexTxt,dnsApexAlias,staticSiteDomain,staticSiteApexDomain,email,emailDns}.bicep` and the "Second domain" block of `Infra/main.bicep`.

## 1. The addresses

- **`www.svnasha.com`** is the site's address and the canonical host (Navin, 2026-12-30; **SV** stands for **Sailing Vessel**). Was: `www.sailingnasha.com` was the canonical host. The apex `svnasha.com`, `sailingnasha.com` and `www.sailingnasha.com` serve the same pages from the same static web app (`svnasha-swa`) and nothing redirects. Every page's canonical link, `og:url` and the sitemap use the fixed canonical address, never the request host ([site-plumbing, canonical addresses](site-plumbing.md#1-canonical-addresses)).
- HTTPS everywhere, certificates managed by Static Web Apps. Subdomains such as `api.` or `boat.` are possible later for the boat's check-ins; the boat uses `https://www.svnasha.com/api/boat/...` today ([boat check-in, boat contract](../boat/boat-checkin.md#1-boat-check-in-contract)).
- A static web app has no "serve both, redirect neither" switch while a default host is set: the default domain is unset in the portal (not in Bicep) so the other hosts answer without a redirect.

## 2. DNS and subscriptions

The domain `sailingnasha.com` (registered through Azure as an App Service Domain) and `svnasha.com` have their DNS in Azure DNS zones in `sub-paid`, resource group `rg-sub-paid`; everything else is in `sub-free`. The Bicep writes records into those zones through modules scoped to the other subscription.

An apex cannot have a CNAME, so each apex is validated by a TXT token and aliased with an A record; the token only exists once the domain's PUT has started, so the first deploy of an apex takes two stages. Each domain has its own token.

Keep auto-renew on and alert well before expiry: the renewal bills to the same subscription, so a billing problem could also let the domain lapse (see [observability, spending alerts](../common/observability.md#7-spending-alerts-and-the-poison-queue)).

## 3. Email

- **Sending only at launch**, from Azure Communication Services Email (`email.bicep`, `emailDns.bicep`): SPF in the apex TXT, two DKIM CNAMEs, a DMARC record (the `rua` address comes from `NASHA_DMARC_RUA`; omitting it on a later deploy removes it, because the record is rewritten each time).
  - The function app's identity holds the custom "SV Nasha email sender" role; the endpoint and sender address are app settings (`Nasha__AlertMail__AcsEndpoint`, `Nasha__AlertMail__Sender`).
- Site emails come from a **no-reply** address (`donotreply@sailingnasha.com`, sent through `svnasha-acs`); replies and contact go through a **contact form** that forwards to Navin's existing email (a placeholder link until built).
- A **mailbox at sailingnasha.com** (Microsoft 365, Google Workspace or forwarding) comes later; the sending records are written so adding one later does not break them.
- Email is never the alarm path and never the deciding channel for an alert: [alarm-delivery](../notify/alarm-delivery.md).
