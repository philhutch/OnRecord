---
id: tenant-authorization
title: Multi-tenant sign-in and authorization
role: contoso
start: 2021-01
end: 2021-09
skills: [C#, .NET, OAuth 2.0 / OpenID Connect]
summary: >
  Added enterprise single sign-on per customer tenant and a resource-based
  permission model.
---
## What

Customers wanted to sign in with their own identity providers and control who
could see which records.

## How

- Implemented OpenID Connect sign-in per tenant, with group-to-role mapping.
- Designed resource-based authorization checks that run in the database query,
  so unauthorized rows never leave the server.
