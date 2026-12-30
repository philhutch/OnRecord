---
id: approval-log
title: A log that auditors trust
role: fabrikam
start: 2016-04
end: 2016-12
skills: [C#, SQL Server, Application security]
summary: Shows who approved what, and proves that nobody changed it later.
---
## What

Auditors only accepted signatures on paper, and that filled a room.

## How

- Tied each entry to the one before it with a checksum, so that a change anywhere shows.
- Worked with outside auditors for a year, until they accepted the log instead of paper.
- Gave them a small tool to check the log on their own laptops.
- People who write to the log can't read it, and the other way round.
- The next three yearly audits had no remarks about approvals.
