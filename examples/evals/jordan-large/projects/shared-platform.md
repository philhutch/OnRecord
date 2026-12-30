---
id: shared-platform
title: One platform for all retailers
role: contoso
start: 2022-02
end: 2022-10
skills: [C#, ASP.NET Core, Entity Framework Core, Azure, Azure SQL, OAuth 2.0 / OpenID Connect, Microsoft Entra ID, Azure Front Door, Application security]
summary: Moved retailers from their own copies of the software to one shared platform.
---
## What

Each retailer had its own copy, so every fix had to go out 300 times.

## How

- Every Entity Framework Core query carries a filter for the signed-in retailer, so that nobody sees another shop's orders.
- Staff sign in with their own company accounts through OpenID Connect, most of them with Microsoft Entra ID.
- Groups in the retailer's directory decide what a person may do, so that a new employee has the right access on the first day.
- Put Azure Front Door in front of the shops, with rules that stop common attacks before they reach the servers.
- Moved 300 retailers in eight months, in groups, each on a date they chose.
- Two outside security tests found nothing serious.
- Cut the hosting bill by 41 percent by shutting down the separate copies.
