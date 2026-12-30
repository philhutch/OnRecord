---
id: product-search
title: Product search
role: contoso
start: 2023-09
end: 2024-02
skills: [C#, Azure AI Search, Redis, REST APIs, OpenAPI, k6]
summary: Shoppers find a product by the words they use, not the supplier's.
---
## What

One search in seven found nothing, often because the supplier used another word.

## How

- Moved the search over 1.2 million products from SQL queries to Azure AI Search.
- Collected the words that shoppers typed and suppliers didn't use, and added the common ones as synonyms.
- Kept the results that people ask for most in Redis for five minutes.
- Published the search as an API with an OpenAPI description, and four partner shops built on it.
- Slowed down programs that asked too often, and told them when to try again.
- Used k6 to send ten times the normal traffic before each winter sale.
- Cut the searches that find nothing from 14 to 5 percent.
