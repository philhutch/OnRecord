---
id: orders-table
title: A bigger orders table without a break
role: contoso
start: 2022-11
end: 2023-04
skills: [T-SQL, Azure SQL, Database performance tuning, PowerShell]
summary: Split an Azure SQL table of 900 million rows while shoppers kept ordering.
---
## What

Every change to the old table stopped new orders for minutes.

## How

- Wrote to the old and the new table at once, compared them for three weeks, then switched in one step.
- Rewrote the eleven slowest queries and their indexes, and halved the load on the database.
- Moved orders older than seven years to cheaper storage, where tax inspectors can still read them.
- Practised the switch four times on a copy of the live data, with PowerShell scripts that ran and checked each step.
- Brings the database back from a backup every quarter to prove that it can be done, in under two hours.
