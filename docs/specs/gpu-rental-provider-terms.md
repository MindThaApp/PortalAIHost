# Provider terms read on 20/12/2026 (fal.ai, Replicate)

Read from the public pages; partly a summary of long pages, so confirm anything that gates a decision. Not a legal review.

Sources: https://fal.ai/terms (updated 8 Sep 2026), https://fal.ai/legal/api-services, https://fal.ai/legal/acceptable-use-policy,
https://replicate.com/terms (updated 1 Apr 2026), https://replicate.com/acceptable-use-policy. Privacy policies, fal DPA/compute terms and Replicate billing docs were not read.

| Point | fal.ai | Replicate |
|---|---|---|
| Restricted places | Anyone in a territory under comprehensive US, EU/member-state or UK HM Treasury sanctions; US export rules. No other UK/EU-specific terms found | Users barred under US law; no use in embargoed countries. No UK/EU-specific terms found |
| Outputs / commercial use | Customer owns its inputs; ownership of outputs not stated; outputs not warranted original; use is "personal or internal business"; third-party model terms apply. Commercial use is not stated: ask fal | Customer gets all right, title and interest "if any" in outputs, including commercial use, subject to each model's own licence |
| Age | 18 or age of majority | 18 or age of majority (parent may consent for a minor) |
| Data | Licence to process inputs; API content not used to train fal's own products; usage data may improve models; third-party model APIs receive the content; no retention period found | Licence to process; trains only the customer's own fine-tunes; anonymised results may improve services; no retention period found (privacy policy not read) |
| Billing | Prepaid credits only; credits expire after 365 days; non-refundable except at fal's discretion; card/ACH in USD; no cap or auto top-up terms found | Pay in arrears (monthly) or prepaid (expires 12 months, non-refundable); auto-reload optional; no account spend cap found in the text |
| Own key in a third-party desktop app | Bars apps integrating with the service "unless first authorised in writing"; a separate API supplement allows "Client Solutions". Not explicit for a desktop app with the user's own key: ask fal before shipping | No ban found; no login sharing, resale or sublicensing; some models (e.g. Flux) require telling end users that the model terms bind them |

Consequences for the adapters
- The Host's own caps (per job, per day, per month) are the only spend control for both; neither provider offers a hard account cap in the text read, so the confirm dialog and caps stay mandatory.
- The owner creates the accounts and keys; the app never creates accounts.
- fal.ai: written authorisation question open (section 6(e)(ix)); commercial-use wording absent. Do not build the adapter until the owner decides whether to ask fal.
- Replicate: no blocker found; show the model-terms notice for models that require it.
