---
id: shipping-mail
title: Shipping notices that arrive
role: northwind
start: 2021-05
end: 2021-10
skills: [C#, Azure Functions, Redis]
summary: Sends 200,000 shipping notices a day.
---
## What

One notice in twelve never reached the customer.

## How

- Stopped writing to addresses that had bounced, and set up the records that let mail companies check the sender.
- Customers choose which notices they get, and the system remembers when they agreed.
- Wrote the texts with the help desk, short enough to read on a locked phone.
- More than 99 percent of the notices now reach the inbox.
