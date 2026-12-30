# Changelog

## [Unreleased]

## [1.6.1] - 2026-12-30

- fix(plugins,sdks): harden webhook env parity, retry storms, SSRF, redirects & release scripts (Waves 3-10)

## [1.6.0] - 2026-12-27

- feat(merchant-api): add discovery, rates, payout estimate/controls, project payment window, SDK/MCP/docs/Elsa parity

## [1.5.3] - 2026-12-08

- fix(wave4b1): connect poll recovery, SDK redirect/HTTPS/cursor-cycle guards, release provenance & ops docs (BUG-1180, BUG-1215, BUG-1216, BUG-1226)
- docs(plugins): add 6-language READMEs (EN/zh-CN/ru/es/de/tr) and YouTube walkthrough previews across all 25 Paymos-labs repos

## [1.5.2] - 2026-11-23

- fix: close bug batches 11-12 across SDKs, CMS plugins, workers, proxy, backup and admin

## [1.5.1] - 2026-11-17

- refactor(checkout): remove product images from invoice products

## [1.5.0] - 2026-11-16

- docs(sdk,drupal): document invoice products[] and update OpenAPI snapshot
- feat(sdk): support invoice products in Go, .NET, and Java SDKs (7.3)
- feat(sdk): add products wire conformance fixtures (7.1)

## [1.4.3] - 2026-11-13

- fix(plugins,publicweb): SDK webhook credit recipes, CMS recovery, redirects and CSP logs (audit 2026-11-13)
- docs(sdk): backfill published mirror changelogs across SDKs and MCP

## [1.4.2] - 2026-11-02

- wip: snapshot shared working tree before merging main
- fix(merge): webhook/TON files take upstream presentation design; DI keeps refund + merchant withdrawal pairs; dotnet-sdk dedupe
- fix(merge): keep both sides for 126 conflicting files (union / semantic JSON merge); Balance.razor keeps ClickToCopy ID column
- wip(refunds): merchant refund plugin work (CMS adapters, PHP SDK, tests) - unverified WIP snapshot

- **403 is no longer reported as an authentication failure.** `PaymosApiException.Kind` is `"permission"` for 403; 401 keeps `"authentication"`.
- **Base URL must use HTTPS.** Plain HTTP is accepted only against a loopback host, which is what a local integration test points at. The API secret signs every request, so a plaintext base URL put that credential on the wire.

- Payment channels: `PaymentChannels` (create, get, list, block, unblock, simulate deposit, bounded
  iterate) and `PaymentChannelDeposits` (get, read). The deposit endpoint is a feed, not a list — its
  `PaymentChannelDepositFeedPage.NextCursor` is never null, `Blocked` explains a stalled position, and
  it deliberately ships no auto-iterator. The three `payment_channel.deposit.*` webhook events decode
  straight into `PaymentChannelDeposit` through the existing generic `WebhookVerifier.ConstructEvent<TData>`
  — no new decoding code. `confirming`/`reorged` are advisory and may arrive out of order; only
  `confirmed` with `IsFinal` true should credit a merchant.

## [1.4.1] - 2026-11-01

- refactor(invoices): remove the multiple-payment toggle

- **403 is no longer reported as an authentication failure.** `PaymosApiException.Kind` is `"permission"` for 403; 401 keeps `"authentication"`.
- **Base URL must use HTTPS.** Plain HTTP is accepted only against a loopback host, which is what a local integration test points at. The API secret signs every request, so a plaintext base URL put that credential on the wire.

- Payment channels: `PaymentChannels` (create, get, list, block, unblock, simulate deposit, bounded
  iterate) and `PaymentChannelDeposits` (get, read). The deposit endpoint is a feed, not a list — its
  `PaymentChannelDepositFeedPage.NextCursor` is never null, `Blocked` explains a stalled position, and
  it deliberately ships no auto-iterator. The three `payment_channel.deposit.*` webhook events decode
  straight into `PaymentChannelDeposit` through the existing generic `WebhookVerifier.ConstructEvent<TData>`
  — no new decoding code. `confirming`/`reorged` are advisory and may arrive out of order; only
  `confirmed` with `IsFinal` true should credit a merchant.

## [1.4.0] - 2026-10-29

- fix(sdk): preserve current refund contracts in TON conformance
- fix(ton): return friendly addresses with existing webhook schema
- feat(sdk-dotnet): add refund create, get and list
- fix: remediate all 28 platform-wide audit findings (2026-10-23)

- **403 is no longer reported as an authentication failure.** `PaymosApiException.Kind` is `"permission"` for 403; 401 keeps `"authentication"`.
- **Base URL must use HTTPS.** Plain HTTP is accepted only against a loopback host, which is what a local integration test points at. The API secret signs every request, so a plaintext base URL put that credential on the wire.

- Payment channels: `PaymentChannels` (create, get, list, block, unblock, simulate deposit, bounded
  iterate) and `PaymentChannelDeposits` (get, read). The deposit endpoint is a feed, not a list — its
  `PaymentChannelDepositFeedPage.NextCursor` is never null, `Blocked` explains a stalled position, and
  it deliberately ships no auto-iterator. The three `payment_channel.deposit.*` webhook events decode
  straight into `PaymentChannelDeposit` through the existing generic `WebhookVerifier.ConstructEvent<TData>`
  — no new decoding code. `confirming`/`reorged` are advisory and may arrive out of order; only
  `confirmed` with `IsFinal` true should credit a merchant.

## [1.3.1] - 2026-10-14

- Fix invoice-late-payment audit findings (tasks 4.1-4.8)

- **403 is no longer reported as an authentication failure.** `PaymosApiException.Kind` is `"permission"` for 403; 401 keeps `"authentication"`.
- **Base URL must use HTTPS.** Plain HTTP is accepted only against a loopback host, which is what a local integration test points at. The API secret signs every request, so a plaintext base URL put that credential on the wire.

- Payment channels: `PaymentChannels` (create, get, list, block, unblock, simulate deposit, bounded
  iterate) and `PaymentChannelDeposits` (get, read). The deposit endpoint is a feed, not a list — its
  `PaymentChannelDepositFeedPage.NextCursor` is never null, `Blocked` explains a stalled position, and
  it deliberately ships no auto-iterator. The three `payment_channel.deposit.*` webhook events decode
  straight into `PaymentChannelDeposit` through the existing generic `WebhookVerifier.ConstructEvent<TData>`
  — no new decoding code. `confirming`/`reorged` are advisory and may arrive out of order; only
  `confirmed` with `IsFinal` true should credit a merchant.

## [1.3.0] - 2026-10-11

- feat(invoices): accept full late payments without reopening invoices

- **403 is no longer reported as an authentication failure.** `PaymosApiException.Kind` is `"permission"` for 403; 401 keeps `"authentication"`.
- **Base URL must use HTTPS.** Plain HTTP is accepted only against a loopback host, which is what a local integration test points at. The API secret signs every request, so a plaintext base URL put that credential on the wire.

- Payment channels: `PaymentChannels` (create, get, list, block, unblock, simulate deposit, bounded
  iterate) and `PaymentChannelDeposits` (get, read). The deposit endpoint is a feed, not a list — its
  `PaymentChannelDepositFeedPage.NextCursor` is never null, `Blocked` explains a stalled position, and
  it deliberately ships no auto-iterator. The three `payment_channel.deposit.*` webhook events decode
  straight into `PaymentChannelDeposit` through the existing generic `WebhookVerifier.ConstructEvent<TData>`
  — no new decoding code. `confirming`/`reorged` are advisory and may arrive out of order; only
  `confirmed` with `IsFinal` true should credit a merchant.

## [1.2.1] - 2026-09-13

- fix(sdk-conformance): восемь копий контракта разошлись с каноном — 403 снова permission
- fix(sdk): HTTPS обязателен, а 403 перестал притворяться ошибкой ключа

- **403 is no longer reported as an authentication failure.** `PaymosApiException.Kind` is `"permission"` for 403; 401 keeps `"authentication"`.
- **Base URL must use HTTPS.** Plain HTTP is accepted only against a loopback host, which is what a local integration test points at. The API secret signs every request, so a plaintext base URL put that credential on the wire.

- Payment channels: `PaymentChannels` (create, get, list, block, unblock, simulate deposit, bounded
  iterate) and `PaymentChannelDeposits` (get, read). The deposit endpoint is a feed, not a list — its
  `PaymentChannelDepositFeedPage.NextCursor` is never null, `Blocked` explains a stalled position, and
  it deliberately ships no auto-iterator. The three `payment_channel.deposit.*` webhook events decode
  straight into `PaymentChannelDeposit` through the existing generic `WebhookVerifier.ConstructEvent<TData>`
  — no new decoding code. `confirming`/`reorged` are advisory and may arrive out of order; only
  `confirmed` with `IsFinal` true should credit a merchant.

## [1.2.0] - 2026-08-27

- release: the changelog rot had a cause, and it was not the one I named
- docs(sdk): the READMEs say static wallets, not payment channels
- feat(sdk): payment-channel webhooks and the flow in every README
- feat(dotnet-sdk): payment channels, and a feed reader that cannot stop early
- feat(sdk-conformance): declare the payment-channel operations
- docs(api): pin the empty-body signing rule and fix the published POST vector

- Payment channels: `PaymentChannels` (create, get, list, block, unblock, simulate deposit, bounded
  iterate) and `PaymentChannelDeposits` (get, read). The deposit endpoint is a feed, not a list — its
  `PaymentChannelDepositFeedPage.NextCursor` is never null, `Blocked` explains a stalled position, and
  it deliberately ships no auto-iterator. The three `payment_channel.deposit.*` webhook events decode
  straight into `PaymentChannelDeposit` through the existing generic `WebhookVerifier.ConstructEvent<TData>`
  — no new decoding code. `confirming`/`reorged` are advisory and may arrive out of order; only
  `confirmed` with `IsFinal` true should credit a merchant.

## [1.1.1] - 2026-08-02

- fix(ecosystem): recover SDK releases

## [1.1.0] - 2026-07-21

- feat(docs): make the developer surface consumable by LLM agents

## [1.0.1] - 2026-07-19

- fix: align SDK problem details semantics

## [1.0.0]

- Initial official SDK.
