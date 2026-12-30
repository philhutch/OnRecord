---
id: carrier-messages
title: Messages to and from carriers
role: northwind
start: 2018-05
end: 2019-02
skills: [C#, Azure, Azure Service Bus, Azure Blob Storage, Event-driven architecture]
summary: Connects the freight system with fourteen carriers.
---
## What

Orders to carriers went out by fax and e-mail, and some got lost.

## How

- Exchanged EDI documents, such as orders and shipping notices, with fourteen carriers.
- Put every message on Azure Service Bus, with a queue for each carrier, so that a slow one doesn't hold up the rest.
- Messages that fail wait in a list with the reason, and staff can send them again without doing anything twice.
- Kept the original files in Azure Blob Storage for two years.
- Spoke with the carriers' own developers every week until each connection was stable.
