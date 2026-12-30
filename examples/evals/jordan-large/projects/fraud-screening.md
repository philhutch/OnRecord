---
id: fraud-screening
title: Screening of suspicious orders
role: contoso
start: 2025-02
end: 2025-07
skills: [C#, Azure, Azure Functions, Azure Event Grid, Azure Cosmos DB, Event-driven architecture]
summary: Stops stolen cards before an order ships, and leaves the doubtful cases to a person.
---
## What

Retailers lost money on orders paid with stolen cards, and found out weeks later.

## How

- Scored each order on 23 signs, such as a delivery address far from the card's country.
- Ran as Azure Functions that Azure Event Grid starts for every new order.
- Kept each shopper's recent orders as one document in Azure Cosmos DB, so that a score needs a single read.
- Held doubtful orders for a desk of four people, with the reasons in plain words.
- Cut money lost to stolen cards by 38 percent in the first quarter, without turning away more honest shoppers.
- Shoppers can see what is stored about them and have it erased within a day.
