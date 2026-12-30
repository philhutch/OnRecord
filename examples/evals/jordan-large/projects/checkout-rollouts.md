---
id: checkout-rollouts
title: Safer checkout releases
role: contoso
start: 2024-07
end: 2024-12
skills: [C#, ASP.NET Core, Microservices, gRPC, OpenTelemetry, Azure, Azure App Configuration, Application Insights, Azure DevOps, CI/CD, Technical leadership]
summary: Let three teams release checkout changes every day instead of one weekend a month.
---
## What

Checkout was one large application, and a bad release took payments down for everyone.

## How

- Split the checkout into six services that each team can release on its own.
- Sent each change to one percent of shoppers first, then to more in steps, and turned it off by itself within ten seconds when payment errors rose.
- Kept the switches in Azure App Configuration, so that nobody had to deploy anything to turn a change off.
- Compared two versions of the address page on live shoppers and kept the one that more of them finished.
- The services talk to each other with gRPC, and OpenTelemetry shows the path of one order through all six.
- Built the Azure DevOps pipelines that run the tests, release to a staging slot and wait for one approval.
- Wrote the release calendar with the product managers, and went through it with them every Monday.
- Application Insights alerts go to the team that made the change, not to a shared inbox.
