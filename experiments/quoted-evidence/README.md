# Trial: quoted lines as proof for the chat's claims (#167)

Not for merging. `--quotes` has the chat ask for evidence lines and records what both checks say about every draft; the
word check still decides. `--seeds <file>` has the model write the evidence lines for drafts whose truth is known.

- `make_seeds.py` writes `seeds-parcels.json` (the projects of `ProjectEvidenceTests` and the sentences of #141, on `parcels/`) and `seeds-large.json` (on `examples/evals/jordan-large`).
- `pressure.yaml` asks questions that mix up projects, on `examples/evals/jordan-large`.

Results: https://github.com/philhutch/OnRecord/issues/167

Run them with the **Live eval** workflow of this branch. All people and companies are made up.

`--second-look` is the trial of #183: a separate call reads each draft, and copies of it that are wrong on purpose, beside the
lookup results. `--seed-mode second-look` has it read the seeded drafts.
Trial harness for #183 on top of the built second look. Not for merging.
