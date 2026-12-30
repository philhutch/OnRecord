---
id: price-lists
title: Nightly price lists
role: fabrikam
start: 2015-01
end: 2015-07
skills: [C#, .NET, SQL Server]
summary: Reads the price lists of 45 suppliers every night.
---
## What

The old import crashed on the largest lists, and someone had to split them by hand.

## How

- Read files of several gigabytes line by line, so that the server never runs out of memory.
- Coped with 45 different layouts by describing each one in a small settings file.
- Sent each supplier a list of the rows that made no sense, with the reason for each.
- Cut the nightly run from six hours to 40 minutes.
