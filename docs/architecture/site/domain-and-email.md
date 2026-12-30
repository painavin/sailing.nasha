# Domain and email

> Feature: [Domain and email](../../features.md#domain-and-email).
> Last updated: 2026-12-30. The addresses the site answers on, the DNS that serves them, and how mail is sent. Operations (the staged deploys, validation tokens, DNS what-if): [deploy runbook](../../guides/deploy.md). SEO, canonical addresses, headers and the content security policy: [site-plumbing](site-plumbing.md).

Code: `Infra/modules/{dnsCname,dnsApexTxt,dnsApexAlias,staticSiteDomain,staticSiteApexDomain,email,emailDns}.bicep` and the "Second domain" block of `Infra/main.bicep` (the parameters named `extra...` are `svnasha.com`'s).

## 1. The addresses

- **`www.svnasha.com`** is the site's address and the canonical host (**SV** stands for **Sailing Vessel**). The apex `svnasha.com` and `www.svnasha.com` serve the site from the static web app `svnasha-swa`. Every page's canonical link, `og:url` and the sitemap use the fixed canonical address, never the request host ([site-plumbing, canonical addresses](site-plumbing.md#1-canonical-addresses)).
- **`sailingnasha.com`** is a second name that also serves the same pages (`sailingnasha.com` and `www.sailingnasha.com`), with no redirect, and signs people in and reaches the blob account like the first.
- HTTPS everywhere, certificates managed by Static Web Apps. Subdomains such as `api.` or `boat.` are possible later for the boat's check-ins; the boat uses `https://www.svnasha.com/api/boat/...` today ([boat check-in, boat contract](../boat/boat-checkin.md#1-boat-check-in-contract)).
- A static web app has no "serve every name, redirect none" switch while a default host is set: the default domain is unset in the portal (not in Bicep) so every host answers without a redirect.

## 2. DNS and subscriptions

The domains `svnasha.com` and `sailingnasha.com` (registered through Azure as App Service Domains) have their DNS in Azure DNS zones in `sub-paid`, resource group `rg-sub-paid`; everything else is in `sub-free`. The Bicep writes records into those zones through modules scoped to the other subscription.

An apex cannot have a CNAME, so each apex is validated by a TXT token and aliased with an A record; the token only exists once the domain's PUT has started, so the first deploy of an apex takes two stages. Each domain has its own token. The `@` TXT record set of a zone has one owner: a value that is not in the list its module writes is removed.

Keep auto-renew on and alert well before expiry: the renewal bills to the same subscription, so a billing problem could also let a domain lapse (see [observability, spending alerts](../common/observability.md#7-spending-alerts-and-the-poison-queue)).

## 3. Email

- **Sending only at launch**, from Azure Communication Services Email (`email.bicep`, `emailDns.bicep`) on the domain `svnasha.com`: SPF and the domain verification in the apex TXT of the `svnasha.com` zone, two DKIM CNAMEs, a DMARC record (the `rua` address comes from `NASHA_DMARC_RUA`; omitting it on a later deploy removes it, because the record is rewritten each time).
  - The function app's identity holds the custom "SV Nasha email sender" role; the endpoint and sender address are app settings (`Nasha__AlertMail__AcsEndpoint`, `Nasha__AlertMail__Sender`) that `Infra/modules/functionApp.bicep` sets from `main.bicep` (built from the same names as the email module's outputs, because the function app module is built first), so a deploy never wipes them. Without the email module they are not set.
  - What we send ourselves is the informational alarm email and its test email ([alarm delivery](../notify/alarm-delivery.md)). Sign-in codes are sent by Entra, from Microsoft, not by us; the alert and budget emails of `svnasha-alerts` are sent by Azure Monitor.
- Site emails come from an **alert** address (`alert@svnasha.com`, sent through `svnasha-acs`); replies and contact go through a **contact form** that forwards to Navin's existing email (a placeholder link until built).
- A **mailbox at svnasha.com** (Microsoft 365, Google Workspace or forwarding) comes later; the sending records are written so adding one later does not break them.
- Email is never the alarm path and never the deciding channel for an alert: [alarm-delivery](../notify/alarm-delivery.md).
- Moving the sender from one email domain to another is four stages (add the new domain, verify it, switch the sender, remove the old one), because re-applying a domain resets its verification and deleting the sender's domain breaks mail: [deploy, section 5.3a](../../guides/deploy.md#53a-moving-the-email-domain).
