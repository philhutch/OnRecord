"""Downloads two public sets of job postings (both MIT) and writes a sample as JSON lines, one text a line."""
import json
import random
import re
import sys
import urllib.request

import pyarrow.parquet as pq

SETS = {
    # Postings on a job board for developers: written with bullets, bold headings and Markdown.
    "djinni": ("lang-uk/recruitment-dataset-job-descriptions-english", "Long Description", None),
    # LinkedIn postings as plain text: headings and items on lines of their own, without bullets.
    "linkedin": ("xanderios/linkedin-job-postings", "description", re.compile(r"software|developer|programmer|devops|\bdata\b|cloud|\.net|full.?stack|back.?end|front.?end", re.I)),
}

name, count, out = sys.argv[1], int(sys.argv[2]), sys.argv[3]
dataset, column, title = SETS[name]
listing = json.load(urllib.request.urlopen(f"https://huggingface.co/api/datasets/{dataset}/parquet"))
urls = [u for splits in listing.values() for files in splits.values() for u in files]
texts = []
for url in urls:
    path, _ = urllib.request.urlretrieve(url)
    table = pq.read_table(path)
    names = [n for n in ("title", "Position") if n in table.column_names]
    for text, job in zip(table[column].to_pylist(), table[names[0]].to_pylist()):
        if text and (title is None or (job and title.search(job))):
            texts.append(text)
random.Random(33).shuffle(texts)
print(f"{name}: {len(texts)} postings, {sum(len(t) > 8000 for t in texts) / len(texts):.1%} over 8,000 characters")
with open(out, "w") as f:
    for text in texts[:count]:
        f.write(json.dumps(text) + "\n")
