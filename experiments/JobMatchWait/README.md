# How long a visitor waits

Measured on 30 December 2026: from pressing "Match posting" to the result on the page. The page, the chat API and its container image are the real ones, with related work turned on, Claude Haiku 5.5, and the made-up record in `examples/evals/jordan-large` (20 projects). The container had a quarter of a processor and 512 MB of memory, on a GitHub runner. The browser ran on the same machine, so a visitor's own connection comes on top.

| Lines in the posting | Postings | Every line looked at | Half were ready within | Slowest |
| --- | --- | --- | --- | --- |
| 10 | 30 | 30 | 10.1 s | 15.6 s |
| 60 | 30 | 30 | 12.7 s | 17.1 s |

Every posting is another mix of the lines in `examples/evals/jordan-large.yaml`, one after the other. Five servers were started for it. The first posting after a start took 13 to 17 seconds for 60 lines and about 15 for ten. The container used 160 MB of memory at most.

Run: [52789228790](https://github.com/philhutch/OnRecord/actions/runs/52789228790). Again: start the **Live eval** workflow from this branch.
