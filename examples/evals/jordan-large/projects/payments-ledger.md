---
id: payments-ledger
title: Payments and refunds ledger
role: contoso
start: 2023-01
end: 2023-09
skills: [C#, .NET, Azure SQL, T-SQL, Domain-driven design, Clean Architecture, xUnit, Integration testing]
summary: Replaced corrections in spreadsheets with a ledger that explains every cent.
---
## What

Finance corrected about 400 payments by hand each month, and nobody could say later why.

## How

- Took payments in eleven currencies, and stored the exchange rate beside each amount.
- Entries are never changed. A refund is a new entry that points to the one it corrects.
- Worked out the rules for part refunds with two accountants, and used the accountants' own words as names in the code.
- Kept those rules in a core project that knows nothing about the database or the web framework.
- Wrote xUnit tests for each rule before the code, about 900 in the end.
- Compared the ledger with the bank's file every night, and sent finance the differences by eight in the morning.
