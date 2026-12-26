# Held-out suggestions

[Experiment details](../../docs/semantic-search.md) · [Expected sources](cases.psv)

Every method keeps the direct column. The last three columns show extra sources after filtering, in rank order. **Bold** means the score would assign “Related”. Other suggestions would receive “Closest on record”. A dash means no suggestion. Labels are experimental, and an existing record ID alone does not establish a match.

| Question or requirement | Target | Direct | Word overlap | MiniLM | BGE |
| --- | --- | --- | --- | --- | --- |
| Entra ID | exact | OAuth 2.0 / OpenID Connect | — | — | — |
| MSSQL administration | exact | SQL Server | — | fabrikam, Azure SQL, reporting-api | Azure SQL, reporting-api, order-platform-migration |
| Backend services using dotnet | exact | C# | — | — | — |
| Code review | exact | Technical leadership | — | — | — |
| Connecting enterprise identity providers | related | — | tenant-authorization | **tenant-authorization**, OAuth 2.0 / OpenID Connect | tenant-authorization, OAuth 2.0 / OpenID Connect |
| What has Jordan done to stop analysts running queries by hand? | related | — | reporting-api | reporting-api | reporting-api |
| Providing technical guidance to a team | related | — | Technical leadership, contoso, order-platform-migration | **Technical leadership**, contoso | **Technical leadership** |
| Database cutover while users stay online | related | — | — | tenant-authorization | — |
| How did Jordan enforce access rules on individual rows? | related | — | — | tenant-authorization, order-platform-migration | tenant-authorization |
| C# and an ORM | related | C# | fabrikam, reporting-api | Entity Framework Core | — |
| Web endpoints for weekly business reports | related | — | reporting-api | **reporting-api**, fabrikam | reporting-api |
| Can Jordan design a storage abstraction behind an API? | related | — | reporting-api, order-platform-migration | — | order-platform-migration, reporting-api |
| C# and mapping directory groups to application roles | related | C# | tenant-authorization, fabrikam | tenant-authorization | tenant-authorization |
| Working on a multi-customer order processing service | related | — | tenant-authorization, contoso | — | — |
| Experience with IBM Db2 | closest | — | — | SQL Server, order-platform-migration | SQL Server |
| Ping Identity federation | closest | — | — | tenant-authorization | — |
| Writing services in Scala | closest | — | — | — | — |
| Has Jordan used NHibernate? | closest | — | — | order-platform-migration | — |
| Ports and adapters architecture | closest | — | Clean Architecture | — | Clean Architecture |
| C# with Amazon Cognito | closest | C# | — | — | — |
| Cloud SQL for MySQL administration | closest | — | Azure SQL, reporting-api, SQL Server | **Azure SQL**, order-platform-migration, SQL Server | **Azure SQL**, **SQL Server**, order-platform-migration |
| Direct responsibility for staff performance reviews | closest | — | — | Technical leadership | — |
| Creating REST endpoints with FastAPI | closest | — | — | — | reporting-api |
| TypeORM for object mapping | closest | — | — | — | — |
| Conversational German | none | — | — | — | — |
| RabbitMQ | none | — | — | — | Azure SQL |
| Project budget ownership | none | — | Kubernetes | — | — |
| Administration of corporate laptops | none | — | — | contoso, fabrikam | — |
| Building dashboards in a car factory | none | — | reporting-api, tenant-authorization | reporting-api | — |
| Preparing tax returns for tenants | none | — | — | — | — |
| Managing a restaurant team | none | — | reporting-api, contoso, Technical leadership | — | — |
| Experience operating a printing press | none | — | — | — | — |
| Open source licence compliance audits | none | — | — | — | — |
| Geographic information systems | none | — | — | SQL Server | — |
