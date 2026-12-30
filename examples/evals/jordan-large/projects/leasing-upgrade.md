---
id: leasing-upgrade
title: Upgrade of the leasing system
role: fabrikam
start: 2016-12
end: 2017-07
skills: [C#, .NET, Integration testing, Git]
summary: Brought a ten-year-old application up to date without stopping the business.
---
## What

Nobody dared to touch the leasing system, because nobody knew all its rules.

## How

- Moved 400,000 lines of Visual Basic to C# in small steps.
- Wrote integration tests around the old behaviour first, to notice when something changed.
- Ran the old and the new version next to each other for a month and compared their results.
- Deleted about a third of the code after checking that nobody used it.
- Asked two retired developers why some of the rules existed.
