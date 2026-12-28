# Preserving the final project lookup

The [last-lookup trial](https://github.com/philhutch/OnRecord/issues/134#issuecomment-8143823555)
found that using the final sentence alone lost the service name in a two-sentence request.
An automatic lookup could then consume the last slot on the wrong project.

## Offline check

From this directory run `dotnet test ../SemanticSearch.Tests -c Release`. With the pinned
MiniLM artifacts available, run `dotnet run -c Release -- lookup-policy`. The command uses
12 fictional pairs, asks about both services in turn and checks that no automatic fetch
can consume the last slot. It compares the last sentence with the entire request using
normalized embeddings. It isolates selection between two passages. It omits the chat
provider, the wider index and tool execution.

With two slots available, last-sentence selection chose the intended service in **12/24**
cases. Whole-question selection reached **21/24**. Including both names still leaves room
for confusion about which one the question excludes.

## Live evaluation on the same fixtures

The separate evaluation harness used the policy in this folder with 128 fictional projects.
Four unrelated Atlas lookups were scripted for one slot remaining, or three for two remaining.
Each path had a five-project cap. Initial leads came from hybrid retrieval. Each adaptive
path could show untried excerpts when the first batch lacked sufficient evidence.
Automatic selection required at least two slots and ranked the untried projects against
the full question. Each condition ran once with Claude Haiku 5.5.

| Method | Slots left | Direct /12 | Paired contrasts /24 | Total useful and linked /36 |
| --- | ---: | ---: | ---: | ---: |
| Fixed 3 leads | 1 | 12 | 24 | 36 |
| Fixed 10 leads | 1 | 12 | 24 | 36 |
| Model chooses after evidence check | 1 | 12 | 24 | 36 |
| Automatic policy with last slot reserved | 1 | 12 | 24 | 36 |
| Model chooses after evidence check | 2 | 12 | 24 | 36 |
| Automatic policy with last slot reserved | 2 | 11 | 24 | 35 |

The reserved-slot arm made zero automatic calls with one slot left. In the two-slot arm
the model recovered all three wrong selections. One direct response returned the right
number without a project citation. All targets ranked first or second. These repeated
fixtures measure failure recovery and do not establish a general advantage over fixed leads.

## Explicit scope

The harness supplied the same four permitted Atlas IDs for four restricted prompts in
each of six conditions. It filtered discovery leads and checked both automatic and
model-requested lookups before execution. No outside project was opened or linked in
24 paths, down from 16 outside opens in the previous trial. The model made no requests
requiring denial during this run. Separate tests exercise rejected IDs and indirect tools.

The caller must supply a trusted scope. An empty list allows no project IDs. Null means
unrestricted. The fictional replay permits the question check, whose fixtures have no
matching approved replies. A deployment would also need to scope any approved replies
and other sources of record content. This experiment does not infer permission from prose.

Keep the final slot available and retain the explicit scope checks. Before enabling automatic
fetching, test whether it helps on unseen lower-ranked projects. The live harness remains
separate from the offline diagnostic. No production consumer is wired to this policy.
