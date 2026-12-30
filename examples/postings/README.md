# Example postings

Made-up job postings, laid out the way people paste them, for testing [job match](../../docs/job-match.md) with the example person.

- `<name>.txt` is the text as pasted.
- `<name>.expected.txt` is what the visitor gets back: each requirement line as `required` or `nice to have`, then the lines that were `skipped`. Words that name a skill on record are in square brackets, with the skill's own name when that is different: `[OAuth = OAuth 2.0 / OpenID Connect]`.

| Posting | What is special about it |
| --- | --- |
| `northwind-backend` | Nothing: headings and bullets. It is the posting in the [pictures of the design](../../docs/job-match.md) |
| `copied-from-a-job-site` | No bullets or blank lines, and the site's own lines around it |
| `job-board-fields` | The site's own fields, and more requirements below the benefits |
| `requirements-in-the-duties` | No requirements heading. They are among the duties |
| `person-specification` | Lists headed "Essential" and "Desirable" |
| `divided-requirements` | One heading, and a list for each part of the job under it |
| `nested-list` | Two lists inside the requirements: nice-to-haves, and one that isn't about what the job takes |
| `unknown-headings` | Headings that no word list knows |
| `headings-with-brackets` | Headings that ask for something in brackets, or only say something, and lines without bullets that are worded like a heading |
| `closing-lines` | Pay and how to apply, with no heading above them |
| `sentences-only` | No list at all |
| `recruiter-email` | An email, with a list in it |
| `cut-lines` | Copied from a PDF, so lines end in the middle of a sentence |
| `markdown`, `emoji` | Markdown marks, and emoji for bullets |
| `bare-list` | Only the skills, with a company name and a contact line. The company name counts, because nothing sets it apart |
| `pay-among-the-requirements` | Pay as one of the bullets. Every bullet under a requirements heading counts |

To add one, copy the layout of a posting and make up the words: no text, company or name from a real one. Use Contoso, Fabrikam or Northwind. Then run the tests of `OnRecord.ChatApi.Tests`. The failure shows what the lines became, and once you have read them and they are right, they go in the expected file.
