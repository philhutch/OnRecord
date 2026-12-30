---
id: partner-updates
title: Shipment updates for partners
role: northwind
start: 2021-01
end: 2021-07
skills: [C#, Webhooks, Azure, Azure Functions, Azure Key Vault, Application security, Technical documentation]
summary: Tells partners the moment something happens to a shipment.
---
## What

Partners asked for the status of every shipment every minute, and most answers were the same.

## How

- Signed every message, so that a partner can check who sent it and that nobody changed it.
- A partner can change its secret without missing a message, because the old and the new one both work for a day.
- Kept the secrets in Azure Key Vault, out of the code and the settings files.
- Tried again for up to a day when a partner's system was down, and waited longer each time.
- Ran as Azure Functions, so that a quiet night costs nothing.
- Wrote a guide with examples, and most partners were connected within a day.
