---
id: order-platform-migration
title: Live migration of the order platform to Azure SQL
role: contoso
start: 2023-02
end: 2023-08
skills: [C#, .NET, Azure SQL, Entity Framework Core, Clean Architecture, Domain-driven design, Technical leadership]
summary: >
  Moved the order domain from a legacy shared database to Azure SQL over six
  months while customers kept using the product.
---
## What

The order domain lived in a shared legacy database that every team wrote to.
Jordan led the move of that domain to its own Azure SQL database behind a clean
domain model, with feature work continuing in parallel.

## How

- Introduced repository interfaces so old and new storage could sit behind the same API.
- Kept read-only projections in the legacy database for reporting systems that
  couldn't move yet.
- Released in stages behind feature flags, so each step could be rolled back.
