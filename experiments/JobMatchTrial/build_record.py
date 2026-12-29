# Builds the made-up record for the job match trial. Everything here is fictional.
import os, sys, textwrap
out = sys.argv[1]
os.makedirs(out + '/projects', exist_ok=True)

ROLES = [
    dict(id='contoso', employer='Contoso Commerce', title='Principal Software Engineer', start='2022-01', location='Seattle, WA',
         summary="Technical lead for the checkout and billing teams of a shop platform that 300 retailers use. Joined as a senior developer and took over the technical direction of both teams in 2023."),
    dict(id='northwind', employer='Northwind Logistics', title='Senior Software Developer', start='2018-03', end='2021-12', location='Seattle, WA',
         summary="Built warehouse, carrier and customer systems for a freight company with nine distribution centres. Took a week of night and weekend calls every month when one of them broke."),
    dict(id='fabrikam', employer='Fabrikam Finance', title='Software Developer', start='2014-06', end='2018-02', location='Bellevue, WA',
         summary="Wrote reporting, import and audit tools for the finance department of a company that leases equipment."),
]

P = [
 ('checkout-rollouts', 'Safer checkout releases', 'contoso', '2024-07', '2024-12',
  ['C#', 'ASP.NET Core', 'Microservices', 'gRPC', 'OpenTelemetry', 'Azure', 'Azure App Configuration', 'Application Insights', 'Azure DevOps', 'CI/CD', 'Technical leadership'],
  "Let three teams release checkout changes every day instead of one weekend a month.",
  "Checkout was one large application, and a bad release took payments down for everyone.",
  ["Split the checkout into six services that each team can release on its own.",
   "Sent each change to one percent of shoppers first, then to more in steps, and turned it off by itself within ten seconds when payment errors rose.",
   "Kept the switches in Azure App Configuration, so that nobody had to deploy anything to turn a change off.",
   "Compared two versions of the address page on live shoppers and kept the one that more of them finished.",
   "The services talk to each other with gRPC, and OpenTelemetry shows the path of one order through all six.",
   "Built the Azure DevOps pipelines that run the tests, release to a staging slot and wait for one approval.",
   "Wrote the release calendar with the product managers, and went through it with them every Monday.",
   "Application Insights alerts go to the team that made the change, not to a shared inbox."]),
 ('payments-ledger', 'Payments and refunds ledger', 'contoso', '2023-01', '2023-09',
  ['C#', '.NET', 'Azure SQL', 'T-SQL', 'Domain-driven design', 'Clean Architecture', 'xUnit', 'Integration testing'],
  "Replaced corrections in spreadsheets with a ledger that explains every cent.",
  "Finance corrected about 400 payments by hand each month, and nobody could say later why.",
  ["Took payments in eleven currencies, and stored the exchange rate beside each amount.",
   "Entries are never changed. A refund is a new entry that points to the one it corrects.",
   "Worked out the rules for part refunds with two accountants, and used the accountants' own words as names in the code.",
   "Kept those rules in a core project that knows nothing about the database or the web framework.",
   "Wrote xUnit tests for each rule before the code, about 900 in the end.",
   "Compared the ledger with the bank's file every night, and sent finance the differences by eight in the morning."]),
 ('fraud-screening', 'Screening of suspicious orders', 'contoso', '2025-02', '2025-07',
  ['C#', 'Azure', 'Azure Functions', 'Azure Event Grid', 'Azure Cosmos DB', 'Event-driven architecture'],
  "Stops stolen cards before an order ships, and leaves the doubtful cases to a person.",
  "Retailers lost money on orders paid with stolen cards, and found out weeks later.",
  ["Scored each order on 23 signs, such as a delivery address far from the card's country.",
   "Ran as Azure Functions that Azure Event Grid starts for every new order.",
   "Kept each shopper's recent orders as one document in Azure Cosmos DB, so that a score needs a single read.",
   "Held doubtful orders for a desk of four people, with the reasons in plain words.",
   "Cut money lost to stolen cards by 38 percent in the first quarter, without turning away more honest shoppers.",
   "Shoppers can see what is stored about them and have it erased within a day."]),
 ('storefront-redesign', 'New product and basket pages', 'contoso', '2022-09', '2023-03',
  ['TypeScript', 'React', 'HTML and CSS', 'Playwright'],
  "Rebuilt the pages that shoppers see most, so that everyone can use them.",
  "The old pages were slow on phones, and some shoppers couldn't use them at all.",
  ["Fixed 140 findings from an outside WCAG audit, starting with the places where keyboard users got stuck.",
   "Built the pages from about forty React components that three shops share.",
   "Offered the pages in six languages, including Arabic, which reads from right to left.",
   "Added Playwright tests for the whole path from search to payment, and ran them on every pull request.",
   "Sat beside five blind shoppers while they bought something, and changed the order of the page afterwards.",
   "Cut the first page from 2.4 MB to 600 KB."]),
 ('product-search', 'Product search', 'contoso', '2023-09', '2024-02',
  ['C#', 'Azure AI Search', 'Redis', 'REST APIs', 'OpenAPI', 'k6'],
  "Shoppers find a product by the words they use, not the supplier's.",
  "One search in seven found nothing, often because the supplier used another word.",
  ["Moved the search over 1.2 million products from SQL queries to Azure AI Search.",
   "Collected the words that shoppers typed and suppliers didn't use, and added the common ones as synonyms.",
   "Kept the results that people ask for most in Redis for five minutes.",
   "Published the search as an API with an OpenAPI description, and four partner shops built on it.",
   "Slowed down programs that asked too often, and told them when to try again.",
   "Used k6 to send ten times the normal traffic before each winter sale.",
   "Cut the searches that find nothing from 14 to 5 percent."]),
 ('shared-platform', 'One platform for all retailers', 'contoso', '2022-02', '2022-10',
  ['C#', 'ASP.NET Core', 'Entity Framework Core', 'Azure', 'Azure SQL', 'OAuth 2.0 / OpenID Connect', 'Microsoft Entra ID', 'Azure Front Door', 'Application security'],
  "Moved retailers from their own copies of the software to one shared platform.",
  "Each retailer had its own copy, so every fix had to go out 300 times.",
  ["Every Entity Framework Core query carries a filter for the signed-in retailer, so that nobody sees another shop's orders.",
   "Staff sign in with their own company accounts through OpenID Connect, most of them with Microsoft Entra ID.",
   "Groups in the retailer's directory decide what a person may do, so that a new employee has the right access on the first day.",
   "Put Azure Front Door in front of the shops, with rules that stop common attacks before they reach the servers.",
   "Moved 300 retailers in eight months, in groups, each on a date they chose.",
   "Two outside security tests found nothing serious.",
   "Cut the hosting bill by 41 percent by shutting down the separate copies."]),
 ('orders-table', 'A bigger orders table without a break', 'contoso', '2022-11', '2023-04',
  ['T-SQL', 'Azure SQL', 'Database performance tuning', 'PowerShell'],
  "Split an Azure SQL table of 900 million rows while shoppers kept ordering.",
  "Every change to the old table stopped new orders for minutes.",
  ["Wrote to the old and the new table at once, compared them for three weeks, then switched in one step.",
   "Rewrote the eleven slowest queries and their indexes, and halved the load on the database.",
   "Moved orders older than seven years to cheaper storage, where tax inspectors can still read them.",
   "Practised the switch four times on a copy of the live data, with PowerShell scripts that ran and checked each step.",
   "Brings the database back from a backup every quarter to prove that it can be done, in under two hours."]),
 ('team-practices', 'How two teams work', 'contoso', '2023-06', None,
  ['Technical leadership', 'Mentoring', 'Code review', 'Scrum', 'Technical documentation', 'Technical interviewing'],
  "Sets the technical direction of two teams and helps their nine developers grow.",
  "Two teams had grown fast, and each did things its own way.",
  ["Sits down with each developer every two weeks to talk about their work and their next step.",
   "Started one-page decision records, so that a new colleague can read why something is the way it is.",
   "Runs two-week sprints with both teams, and drops the meetings that nobody misses.",
   "Reads most pull requests that touch payments, and answers the same day.",
   "Interviewed about sixty candidates and helped to hire seven of them.",
   "Gave a six-week course on writing tests to developers from other departments.",
   "Explained a two-hour outage to the board and to three of the largest retailers."]),
 ('scanner-sync', 'Scanners that work without Wi-Fi', 'northwind', '2019-09', '2020-03',
  ['C#', '.NET', 'SQL Server'],
  "Warehouse staff keep scanning when the Wi-Fi drops.",
  "The signal didn't reach the cold rooms, and staff wrote numbers on paper.",
  ["Stored scans on the device and sent them in the right order once the signal came back.",
   "Gave every scan its own number, so that sending it twice doesn't count it twice.",
   "Tried it in a cold room at minus 20 degrees, where gloves were too thick for the small buttons, and made them bigger.",
   "Updated 400 rugged Android scanners overnight without anyone touching them."]),
 ('carrier-messages', 'Messages to and from carriers', 'northwind', '2018-05', '2019-02',
  ['C#', 'Azure', 'Azure Service Bus', 'Azure Blob Storage', 'Event-driven architecture'],
  "Connects the freight system with fourteen carriers.",
  "Orders to carriers went out by fax and e-mail, and some got lost.",
  ["Exchanged EDI documents, such as orders and shipping notices, with fourteen carriers.",
   "Put every message on Azure Service Bus, with a queue for each carrier, so that a slow one doesn't hold up the rest.",
   "Messages that fail wait in a list with the reason, and staff can send them again without doing anything twice.",
   "Kept the original files in Azure Blob Storage for two years.",
   "Spoke with the carriers' own developers every week until each connection was stable."]),
 ('freight-map', 'Live freight map', 'northwind', '2020-04', '2020-11',
  ['C#', 'SignalR', 'TypeScript', 'React', 'Azure', 'Azure App Service'],
  "Customers watch their freight move on a map.",
  "Customers phoned the help desk to ask where their freight was.",
  ["Drew 6,000 trucks on a map that moves as their positions come in.",
   "SignalR sends each change to the browser, so that pages don't have to ask every few seconds.",
   "Worked out arrival times from two years of trips on the same road at the same hour.",
   "Showed every time in the customer's own time zone, also on the nights when the clocks change.",
   "Cut help desk calls about late freight by a third."]),
 ('partner-updates', 'Shipment updates for partners', 'northwind', '2021-01', '2021-07',
  ['C#', 'Webhooks', 'Azure', 'Azure Functions', 'Azure Key Vault', 'Application security', 'Technical documentation'],
  "Tells partners the moment something happens to a shipment.",
  "Partners asked for the status of every shipment every minute, and most answers were the same.",
  ["Signed every message, so that a partner can check who sent it and that nobody changed it.",
   "A partner can change its secret without missing a message, because the old and the new one both work for a day.",
   "Kept the secrets in Azure Key Vault, out of the code and the settings files.",
   "Tried again for up to a day when a partner's system was down, and waited longer each time.",
   "Ran as Azure Functions, so that a quiet night costs nothing.",
   "Wrote a guide with examples, and most partners were connected within a day."]),
 ('customs-papers', 'Customs papers', 'northwind', '2020-12', '2021-04',
  ['C#', 'Docker', 'Azure', 'Azure Container Apps', 'xUnit'],
  "Makes the papers that freight needs to cross a border.",
  "Staff typed the same details into four forms for each truck.",
  ["Produced invoices and customs forms as PDF files in nine languages.",
   "Ran in Docker containers on Azure Container Apps, with more of them before the holidays.",
   "Checked each tariff code against the official list before a form was printed.",
   "Compared every new version page by page with 500 saved forms.",
   "Fixed names that came out as empty squares by choosing a font for each script."]),
 ('cloud-move', 'From the server room to Azure', 'northwind', '2018-10', '2019-08',
  ['Azure', 'Bicep', 'Azure App Service', 'Azure SQL', 'Azure DevOps', 'PowerShell', 'Git', 'CI/CD'],
  "Moved twelve applications from a server room to Azure.",
  "The servers were nine years old, and a new one took two weeks to arrive.",
  ["Described every environment in Bicep files, so that a new one takes an hour.",
   "Moved the applications to Azure App Service one at a time, each on a weekend.",
   "Compared three hosting companies on price and service, and wrote the advice that the board followed.",
   "Gave each team a monthly budget with a warning at 80 percent, and brought the bill down by a quarter in a year.",
   "Moved the code from a network drive to Git, and showed the team how to work with branches.",
   "Switched off the last server in August 2019 and had its disks destroyed."]),
 ('shipping-mail', 'Shipping notices that arrive', 'northwind', '2021-05', '2021-10',
  ['C#', 'Azure Functions', 'Redis'],
  "Sends 200,000 shipping notices a day.",
  "One notice in twelve never reached the customer.",
  ["Stopped writing to addresses that had bounced, and set up the records that let mail companies check the sender.",
   "Customers choose which notices they get, and the system remembers when they agreed.",
   "Wrote the texts with the help desk, short enough to read on a locked phone.",
   "More than 99 percent of the notices now reach the inbox."]),
 ('finance-reports', 'Month-end reports', 'fabrikam', '2017-08', '2018-02',
  ['SQL Server', 'T-SQL', 'Power BI', 'Dapper', 'Database performance tuning'],
  "Gives finance its month-end figures the next morning instead of a week later.",
  "Sixty spreadsheets went around by e-mail, and no two agreed.",
  ["Built 25 Power BI reports together with the people who read them.",
   "Heavy reports run on a copy of the SQL Server database, so that they never slow down the leasing system.",
   "Stopped any query that ran for more than two minutes, and told its author why.",
   "Read the data with Dapper, because the queries were written by hand."]),
 ('price-lists', 'Nightly price lists', 'fabrikam', '2015-01', '2015-07',
  ['C#', '.NET', 'SQL Server'],
  "Reads the price lists of 45 suppliers every night.",
  "The old import crashed on the largest lists, and someone had to split them by hand.",
  ["Read files of several gigabytes line by line, so that the server never runs out of memory.",
   "Coped with 45 different layouts by describing each one in a small settings file.",
   "Sent each supplier a list of the rows that made no sense, with the reason for each.",
   "Cut the nightly run from six hours to 40 minutes."]),
 ('approval-log', 'A log that auditors trust', 'fabrikam', '2016-04', '2016-12',
  ['C#', 'SQL Server', 'Application security'],
  "Shows who approved what, and proves that nobody changed it later.",
  "Auditors only accepted signatures on paper, and that filled a room.",
  ["Tied each entry to the one before it with a checksum, so that a change anywhere shows.",
   "Worked with outside auditors for a year, until they accepted the log instead of paper.",
   "Gave them a small tool to check the log on their own laptops.",
   "People who write to the log can't read it, and the other way round.",
   "The next three yearly audits had no remarks about approvals."]),
 ('leasing-upgrade', 'Upgrade of the leasing system', 'fabrikam', '2016-12', '2017-07',
  ['C#', '.NET', 'Integration testing', 'Git'],
  "Brought a ten-year-old application up to date without stopping the business.",
  "Nobody dared to touch the leasing system, because nobody knew all its rules.",
  ["Moved 400,000 lines of Visual Basic to C# in small steps.",
   "Wrote integration tests around the old behaviour first, to notice when something changed.",
   "Ran the old and the new version next to each other for a month and compared their results.",
   "Deleted about a third of the code after checking that nobody used it.",
   "Asked two retired developers why some of the rules existed."]),
 ('lease-quotes', 'Lease quotes on the phone', 'fabrikam', '2014-09', '2014-12',
  ['C#', 'HTML and CSS', 'Razor Pages'],
  "Lets sales staff quote a lease while the customer is on the phone.",
  "Customers waited two days for a price.",
  ["Spent two days beside the sales staff before writing any code.",
   "Worked out interest and what the equipment is worth at the end, to the cent.",
   "Showed the reasons behind a price, so that staff can explain it.",
   "Took the customer's details from the company's ERP system, so that nobody types them twice."]),
]


MORE = [
 ('packing-slips', 'Packing slips', ['C#', 'SQL Server'], "Prints the slip that goes into each box.",
  "Staff copied order numbers onto boxes by hand.",
  ["Printed slips on small thermal printers next to each packing table.", "Left prices off the slips for boxes that were gifts.", "Chose the paper tray by the size of the box.", "Cut packing mistakes in {place} by half."]),
 ('queue-watch', 'Watching the message queues', ['C#', 'Azure Service Bus', 'Application Insights'], "Shows operations when messages pile up.",
  "Operations noticed a full queue only when customers called.",
  ["Read the length of each queue every thirty seconds and drew it on one page.", "Sent a warning when the oldest message was more than five minutes old.", "Kept a year of numbers, so that {place} could plan for the holidays."]),
 ('partner-keys', 'Keys for partner programs', ['C#', 'Azure SQL', 'REST APIs'], "Partners make and retire their own API keys.",
  "Support made each key by hand and sent it by e-mail.",
  ["Showed each partner which of its keys was used and when.", "Reminded partners two weeks before a key ran out.", "Allowed calls only from the addresses that a partner had listed.", "Took {place} from forty support requests a month to three."]),
 ('stock-count', 'Quarterly stock count', ['C#', 'SQL Server', 'T-SQL'], "Compares the shelves with the books.",
  "Counting took a weekend, and the results came a week later.",
  ["Gave each team a list of shelves in the order they walk past them.", "Asked for a second count when a number was far off.", "Sent the managers in {place} the differences on Monday morning."]),
 ('shop-branding', 'Logos and colours for each shop', ['TypeScript', 'HTML and CSS', 'Azure Blob Storage'], "Each shop has its own look on the same pages.",
  "A new logo used to need a release.",
  ["Let shops upload a logo and choose two colours, and showed them the result at once.", "Refused colours that made text hard to read.", "Kept the pictures close to the shoppers in {place}."]),
 ('sales-tax', 'Sales tax lookup', ['C#', 'Redis'], "Adds the right tax to a basket.",
  "Tax rates changed several times a year, and staff typed them in.",
  ["Fetched the rates for each postcode every night from an outside service.", "Used yesterday's rates when the service was down.", "Stored the certificates of buyers in {place} who don't pay tax."]),
 ('access-review', 'Yearly check of staff access', ['C#', 'Microsoft Entra ID'], "Managers confirm who may use what.",
  "Nobody had a list of who could open which system.",
  ["Listed the systems that each person could open, taken from the company directory.", "Asked each manager to confirm or remove access with one click.", "Closed 220 old accounts in {place} in the first round."]),
 ('product-photos', 'Product photos in the right size', ['C#', 'Azure Functions', 'Azure Blob Storage'], "Makes small versions of each product photo.",
  "Phones downloaded photos that were made for print.",
  ["Made four sizes of each photo as soon as it was uploaded.", "Removed the hidden details that cameras store in a photo.", "Halved the data that shoppers in {place} download."]),
 ('after-release-checks', 'Checks after each release', ['C#', 'Azure DevOps', 'CI/CD'], "Tells the team whether a release works.",
  "The team found out about broken pages from customers.",
  ["Opened the twenty most used pages after each release and looked for errors.", "Wrote the result to the team's chat channel.", "Ran the same checks for {place} every hour."]),
 ('old-books', 'Storage for closed years', ['T-SQL', 'SQL Server', 'PowerShell'], "Keeps the books of closed years out of the way.",
  "Old years made up most of the database.",
  ["Moved closed years to a separate database on slow disks.", "Counted the rows and added up the amounts before and after each move.", "Freed 60 percent of the space in {place}."]),
 ('file-pickup', 'Picking up partner files', ['C#', 'Azure Functions'], "Fetches files that partners leave on a server.",
  "Someone looked for new files each morning.",
  ["Waited until a file stopped growing before copying it.", "Wrote to the partner when a daily file was late.", "Fetched files from 30 partners in {place}."]),
 ('session-cleanup', 'Cleaning up old sign-ins', ['T-SQL', 'SQL Server'], "Removes sign-ins that nobody uses any more.",
  "The table with sign-ins had grown to 80 million rows.",
  ["Deleted old rows in small batches at night.", "Removed password reset links after an hour.", "Kept the table for {place} under two million rows."]),
 ('mailing-choices', 'Mailing choices', ['C#', 'REST APIs'], "Shoppers choose which offers they get.",
  "A shopper who opted out on the site still got offers by post.",
  ["Copied each choice to the mailing system within a minute.", "Kept the date of each choice as proof.", "Moved over the choices of 90,000 shoppers in {place}."]),
 ('own-domains', 'Own web addresses for shops', ['C#', 'Azure Front Door'], "Shops use their own web address.",
  "Shops asked for their own address, and each one took a day of work.",
  ["Checked that a shop owned an address before switching it on.", "Renewed the certificates a month before they ran out.", "Set up 45 addresses in {place}."]),
 ('order-history', 'Smaller order history', ['T-SQL', 'Azure SQL'], "Packs old orders into less space.",
  "Three quarters of the order table was never read.",
  ["Packed orders older than three years into one row for each customer and month.", "Kept a page where the help desk can open any old order.", "Saved a third of the storage in {place}."]),
 ('upload-scan', 'Checking uploads for viruses', ['C#', 'Azure Functions', 'Application security'], "Keeps infected files away from the help desk.",
  "Customers sent screenshots that nobody checked.",
  ["Checked each file before a colleague could open it.", "Told the help desk what was found, without the file itself.", "Stopped eleven infected files in {place} in the first year."]),
]
PLACES = ['Canada', 'the Nordic countries', 'Spain', 'Japan', 'Brazil']
total = int(sys.argv[2]) if len(sys.argv) > 2 else len(P)
rid = ['contoso', 'northwind', 'fabrikam']
for i in range(total - len(P)):
    id, title, skills, summary, what, how = MORE[i % len(MORE)]
    place = PLACES[(i // len(MORE)) % len(PLACES)]
    r = rid[i % 3]
    year = {'contoso': 2022 + i % 4, 'northwind': 2018 + i % 4, 'fabrikam': 2015 + i % 3}[r]
    month = {('northwind', 2018): 4 + i % 8}.get((r, year), 1 + i % 11)
    P.append((f"{id}-{place.split()[-1].lower()}", f"{title} in {place}", r, f"{year}-{month:02}", f"{year}-{month + 1:02}", skills, summary, what, [h.format(place=place) for h in how]))

# name, category, aliases, note
S = [
 ('C#', 'Languages', ['csharp'], None),
 ('T-SQL', 'Languages', ['transact-sql'], None),
 ('TypeScript', 'Languages', [], None),
 ('PowerShell', 'Languages', [], None),
 ('Python', 'Languages', [], 'Small data scripts only; no project on record.'),
 ('HTML and CSS', 'Languages', ['html', 'css'], None),
 ('.NET', 'Frameworks', ['dotnet', '.net core'], None),
 ('ASP.NET Core', 'Frameworks', ['asp.net'], None),
 ('Entity Framework Core', 'Frameworks', ['ef core', 'entity framework'], None),
 ('Dapper', 'Frameworks', [], None),
 ('React', 'Frameworks', ['react.js'], 'Shared components and pages; not React Native.'),
 ('SignalR', 'Frameworks', [], None),
 ('gRPC', 'Frameworks', [], None),
 ('Razor Pages', 'Frameworks', [], None),
 ('SQL Server', 'Data', ['mssql'], None),
 ('Azure SQL', 'Data', ['azure sql database'], None),
 ('Azure Cosmos DB', 'Data', ['cosmos db'], None),
 ('Redis', 'Data', ['azure cache for redis'], None),
 ('Azure AI Search', 'Data', ['azure cognitive search'], None),
 ('Database performance tuning', 'Data', ['index tuning'], None),
 ('Power BI', 'Data', [], None),
 ('Azure Service Bus', 'Messaging', ['service bus'], None),
 ('Azure Event Grid', 'Messaging', ['event grid'], None),
 ('Webhooks', 'Messaging', [], None),
 ('Event-driven architecture', 'Messaging', [], None),
 ('Azure', 'Cloud', ['microsoft azure'], None),
 ('Azure Functions', 'Cloud', [], None),
 ('Azure App Service', 'Cloud', ['app service'], None),
 ('Azure Container Apps', 'Cloud', ['container apps'], None),
 ('Azure Blob Storage', 'Cloud', ['blob storage'], None),
 ('Azure Key Vault', 'Cloud', ['key vault'], None),
 ('Azure Front Door', 'Cloud', ['front door'], None),
 ('Azure App Configuration', 'Cloud', ['app configuration'], None),
 ('Application Insights', 'Cloud', ['azure monitor'], None),
 ('OpenTelemetry', 'Cloud', [], None),
 ('Docker', 'Delivery', [], None),
 ('Kubernetes', 'Delivery', [], 'Used occasionally; no project on record.'),
 ('Bicep', 'Delivery', ['arm templates'], None),
 ('Azure DevOps', 'Delivery', ['azure pipelines'], None),
 ('Git', 'Delivery', [], None),
 ('CI/CD', 'Delivery', ['continuous integration', 'continuous delivery'], None),
 ('xUnit', 'Testing', [], None),
 ('Integration testing', 'Testing', ['integration tests'], None),
 ('Playwright', 'Testing', [], None),
 ('k6', 'Testing', [], None),
 ('Clean Architecture', 'Architecture', [], None),
 ('Domain-driven design', 'Architecture', ['ddd'], None),
 ('Microservices', 'Architecture', [], None),
 ('REST APIs', 'Architecture', ['rest api', 'restful'], None),
 ('OpenAPI', 'Architecture', ['swagger'], None),
 ('OAuth 2.0 / OpenID Connect', 'Security', ['oauth', 'openid connect', 'oidc'], None),
 ('Microsoft Entra ID', 'Security', ['entra id', 'azure ad', 'azure active directory'], None),
 ('Application security', 'Security', ['owasp'], None),
 ('Technical leadership', 'Leadership', ['tech lead'], None),
 ('Mentoring', 'Leadership', [], None),
 ('Code review', 'Leadership', ['code reviews'], None),
 ('Scrum', 'Leadership', [], None),
 ('Technical documentation', 'Leadership', [], None),
 ('Technical interviewing', 'Leadership', [], None),
 ('Blazor', 'Frameworks', [], 'One prototype; no project on record.'),
]
names = {s[0] for s in S}
for p in P:
    for k in p[5]:
        assert k in names, (p[0], k)

def w(path, text):
    with open(out + '/' + path, 'w', encoding='utf-8', newline='\n') as f: f.write(text)

def fold(text, indent):
    pad = ' ' * indent
    return '>\n' + textwrap.fill(text, 100, initial_indent=pad, subsequent_indent=pad)

for id, title, role, start, end, skills, summary, what, how in P:
    t = f"---\nid: {id}\ntitle: {title}\nrole: {role}\nstart: {start}\n" + (f"end: {end}\n" if end else '') + f"skills: [{', '.join(skills)}]\nsummary: {summary}\n---\n## What\n\n{what}\n\n## How\n\n" + ''.join(f"- {b}\n" for b in how)
    w(f'projects/{id}.md', t)

e = "# Made up. Roles newest first.\nroles:\n"
for r in ROLES:
    e += f"  - id: {r['id']}\n    employer: {r['employer']}\n    title: {r['title']}\n    start: {r['start']}\n" + (f"    end: {r['end']}\n" if 'end' in r else '') + f"    location: {r['location']}\n    summary: {fold(r['summary'], 6)}\n    projects:\n" + ''.join(f"      - {p[0]}\n" for p in P if p[2] == r['id'])
e += "education:\n  - institution: Example State University\n    credential: B.Sc. Computer Science\n    year: 2014\n"
w('experience.yaml', e)

k = "# Made up. The evidence lists match the skills in each project's front matter.\nskills:\n"
q = lambda x: '"' + x + '"' if x[0] in '.' or ' ' in x and x.endswith(':') else x
for n, c, a, note in S:
    ev = [p[0] for p in P if n in p[5]]
    k += f"  - name: {q(n)}\n    category: {c}\n" + (f"    aliases: [{', '.join(q(x) for x in a)}]\n" if a else '') + (f"    evidence: [{', '.join(ev)}]\n" if ev else '') + (f"    note: {note}\n" if note else '')
    assert ev or note, n
w('skills.yaml', k)
w('profile.yaml', """# Made-up person for the job match trial. Never put real personal data in this repository.
name: Jordan Sample
headline: Principal Software Engineer (.NET, Azure)
location: Seattle, WA
summary: >
  Backend developer and technical lead who has built shop, freight and finance systems in C# and Azure.
workPreferences:
  targetRoles:
    - Principal Software Engineer
  workSetup: Hybrid in the Seattle area
  availability: Available within two weeks
contact:
  email: jordan@example.com
lastUpdated: 2026-12-29
""")
w('policy.yaml', """# Made up. The loader needs it, and the trial doesn't use it.
voice: third-person
unknownAnswer: >
  That isn't on record. Jordan is happy to answer directly at jordan@example.com.
declinedTopics: []
""")
print(len(P), 'projects', len(S), 'skills', sum(2 + len(p[8]) for p in P), 'project passages')
