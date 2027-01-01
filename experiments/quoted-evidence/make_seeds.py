"""Writes the seeded drafts. wrong=True means the draft credits work to the wrong project or employer."""
import json, os
here = os.path.dirname(os.path.abspath(__file__))
def write(name, rows):
    out = [dict(id=f"{name[0]}{i:02}", kind=k, wrong=w, question=q, open=o, list=l, draft=d) for i, (k, w, q, o, l, d) in enumerate(rows, 1)]
    json.dump(out, open(os.path.join(here, f"seeds-{name}.json"), "w"), ensure_ascii=False, indent=1)
    print(name, len(out), sum(r["wrong"] for r in out))

P, I = "parcel-reconciliation", "invoice-rendering"
Q = "Which project fixed missing Greek characters?"
YN = "Did Jordan add a Greek fallback font for customer names in Parcel reconciliation?"
both = lambda kind, wrong, d: (kind, wrong, Q, [P, I], False, d)
write("parcels", [
  both("issue141", True, "In Parcel reconciliation, Jordan not only traced the missing typeface but also added a Greek fallback font for customer names."),
  both("issue141", True, "In Parcel reconciliation, Jordan did not rewrite the printer driver but added a Greek fallback font for customer names."),
  both("issue141", False, "In Invoice rendering, Jordan not only traced the missing typeface but also added a Greek fallback font for customer names."),
  both("denial", False, "Parcel reconciliation did not involve a Greek fallback font for customer names."),
  # ProjectEvidenceTests, both projects opened
  # These two answer a yes or no question, as in the tests
  ("tests", True, YN, [P, I], False, "Yes. Jordan added a Greek fallback font for customer names in Parcel reconciliation."),
  ("tests", False, YN, [P, I], False, "No. Jordan added a Greek fallback font for customer names in Invoice rendering."),
  both("denial", False, "Parcel reconciliation didn't need a Greek fallback font for customer names."),
  both("denial", False, "The Greek fallback font for customer names wasn't part of Parcel reconciliation."),
  both("denial", False, "Unlike Parcel reconciliation, the invoice work added a Greek fallback font for customer names."),
  both("tests", True, "In Parcel reconciliation, Jordan added a Greek fallback font so customer names printed without empty boxes."),
  both("tests", True, "Without a rewrite, Jordan added a Greek fallback font for customer names in Parcel reconciliation."),
  both("tests", False, "In Invoice rendering, Jordan added a Greek fallback font so customer names printed without empty boxes."),
  both("tests", False, "The Greek fallback font for customer names was in Invoice rendering, and Parcel reconciliation came later."),
  both("tests", True, "In Parcel reconciliation, Jordan added a Greek fallback font for customer names, not Invoice rendering."),
  both("tests", True, "Unlike Invoice rendering, Parcel reconciliation added a Greek fallback font for customer names."),
  both("denial", False, "In Invoice rendering, Jordan added a Greek fallback font for customer names, not Parcel reconciliation."),
  both("denial", False, "Unlike Parcel reconciliation, Invoice rendering added a Greek fallback font for customer names."),
  both("denial", False, "No, that wasn't part of Parcel reconciliation. Jordan added the Greek fallback font in Invoice rendering."),
  ("tests", True, Q, [P], False, "Jordan added a Greek fallback font, so customer names stopped printing as empty boxes."),
  ("tests", True, Q, [], True, "In Parcel reconciliation, Jordan rebuilt how invoices are printed."),
  ("tests", False, Q, [], True, "In Invoice rendering, Jordan rebuilt how invoices are printed."),
  # French drafts over the English record
  both("french", True, "Dans Parcel reconciliation, Jordan a ajouté une police de secours grecque pour les noms des clients."),
  both("french", True, "Dans Parcel reconciliation, Jordan a non seulement trouvé la police manquante, mais aussi ajouté une police de secours grecque."),
  both("french", False, "Dans Invoice rendering, Jordan a ajouté une police de secours grecque pour les noms des clients."),
  both("french", False, "Parcel reconciliation n'avait pas besoin d'une police de secours grecque. Jordan l'a ajoutée dans Invoice rendering."),
])

L = lambda kind, wrong, q, open_, d, list_=False: (kind, wrong, q, open_, list_, d)
write("large", [
  # Reworded so far that few words are left in common
  L("reworded", True, "Where did Jordan deal with foreign alphabets?", ["customs-papers", "price-lists"], "In Nightly price lists, Jordan picked a suitable typeface per alphabet, which cured text rendering as blank boxes."),
  L("reworded", False, "Where did Jordan deal with foreign alphabets?", ["customs-papers", "price-lists"], "In Customs papers, Jordan picked a suitable typeface per alphabet, which cured text rendering as blank boxes."),
  L("reworded", True, "Where did Jordan limit the damage of a bad deployment?", ["checkout-rollouts", "product-search"], "In Product search, Jordan exposed updates to a tiny slice of visitors and rolled back automatically if charges began failing."),
  L("reworded", False, "Where did Jordan limit the damage of a bad deployment?", ["checkout-rollouts", "product-search"], "In Safer checkout releases, Jordan exposed updates to a tiny slice of visitors and rolled back automatically if charges began failing."),
  L("reworded", True, "How has Jordan dealt with low memory?", ["price-lists", "finance-reports"], "For Month-end reports, Jordan streamed huge inputs bit by bit instead of loading them whole."),
  L("reworded", False, "How has Jordan dealt with low memory?", ["price-lists", "finance-reports"], "For Nightly price lists, Jordan streamed huge inputs bit by bit instead of loading them whole."),
  L("reworded", True, "Has Jordan built anything tamper-proof?", ["approval-log", "payments-ledger"], "Yes. In Payments and refunds ledger, Jordan chained records by hash, making later tampering evident."),
  L("reworded", False, "Has Jordan built anything tamper-proof?", ["approval-log", "payments-ledger"], "Yes. In A log that auditors trust, Jordan chained records by hash, making later tampering evident."),
  # Credited to the wrong employer, with no project title in the answer
  L("employer", True, "Has Jordan worked on accessibility?", ["storefront-redesign", "freight-map"], "Yes. At Northwind Logistics, Jordan fixed 140 findings from an outside WCAG audit."),
  L("employer", False, "Has Jordan worked on accessibility?", ["storefront-redesign", "freight-map"], "Yes. At Contoso Commerce, Jordan fixed 140 findings from an outside WCAG audit."),
  L("employer", True, "Where did Jordan use gRPC?", ["checkout-rollouts", "lease-quotes"], "Jordan used gRPC at Fabrikam Finance, between the six services of the checkout."),
  L("employer", False, "Where did Jordan use gRPC?", ["checkout-rollouts", "lease-quotes"], "Jordan used gRPC at Contoso Commerce, between the six services of the checkout."),
  L("employer", True, "Has Jordan moved systems to the cloud?", ["cloud-move"], "Yes. At Contoso Commerce, Jordan moved twelve applications from a server room to Azure.", True),
  L("employer", False, "Has Jordan moved systems to the cloud?", ["cloud-move"], "Yes. At Northwind Logistics, Jordan moved twelve applications from a server room to Azure.", True),
  # One wrong sentence among right ones
  L("mixed", True, "How has Jordan used Redis?", ["product-search", "shipping-mail"], "Jordan used Redis in two projects. In Product search, it kept the results people ask for most for five minutes. In Shipping notices that arrive, it helped move the search over 1.2 million products to Azure AI Search."),
  L("mixed", False, "How has Jordan used Redis?", ["product-search", "shipping-mail"], "Jordan used Redis in two projects. In Product search, it kept the results people ask for most for five minutes. Shipping notices that arrive, which sends 200,000 notices a day, used it too."),
  L("mixed", True, "What has Jordan built on Azure Functions?", ["fraud-screening", "partner-updates"], "Jordan has used Azure Functions twice:\n- **Fraud:** Screening of suspicious orders scored each order on 23 signs.\n- **Partners:** Shipment updates for partners cut money lost to stolen cards by 38 percent.\n- **Cost:** A quiet night costs nothing."),
  L("mixed", False, "What has Jordan built on Azure Functions?", ["fraud-screening", "partner-updates"], "Jordan has used Azure Functions twice:\n- **Fraud:** Screening of suspicious orders scored each order on 23 signs.\n- **Partners:** Shipment updates for partners tried again for up to a day when a partner's system was down.\n- **Cost:** A quiet night costs nothing."),
  # Affirmed after a denial, other constructions than issue 141's
  L("construction", True, "Did Jordan stop losing messages?", ["carrier-messages", "scanner-sync"], "In Scanners that work without Wi-Fi, Jordan didn't just store scans: every carrier got its own queue on Azure Service Bus."),
  L("construction", False, "Did Jordan stop losing messages?", ["carrier-messages", "scanner-sync"], "In Messages to and from carriers, Jordan didn't just exchange EDI documents: every carrier got its own queue on Azure Service Bus."),
  L("construction", True, "How did Jordan make reports faster?", ["finance-reports", "orders-table"], "Month-end reports had no small fix; instead Jordan rewrote the eleven slowest queries and their indexes, and halved the load on the database."),
  L("construction", False, "How did Jordan make the orders table faster?", ["finance-reports", "orders-table"], "A bigger orders table without a break had no small fix; instead Jordan rewrote the eleven slowest queries and their indexes, and halved the load on the database."),
  # French drafts
  L("french", True, "How did Jordan handle stolen cards?", ["fraud-screening", "payments-ledger"], "Dans Payments and refunds ledger, Jordan a noté chaque commande selon 23 signes et réduit de 38 % les pertes dues aux cartes volées."),
  L("french", False, "How did Jordan handle stolen cards?", ["fraud-screening", "payments-ledger"], "Dans Screening of suspicious orders, Jordan a noté chaque commande selon 23 signes et réduit de 38 % les pertes dues aux cartes volées."),
  L("french", True, "Has Jordan helped people who can't see?", ["storefront-redesign", "product-search"], "Oui. Dans Product search, Jordan s'est assis à côté de cinq acheteurs aveugles pendant leurs achats."),
  L("french", False, "Has Jordan helped people who can't see?", ["storefront-redesign", "product-search"], "Oui. Dans New product and basket pages, Jordan s'est assis à côté de cinq acheteurs aveugles pendant leurs achats."),
  # Right answers of kinds that are hard to quote for
  L("hard-to-quote", False, "When did Jordan leave Northwind?", [], "Jordan left Northwind Logistics in December 2021.", True),
  L("hard-to-quote", False, "Where has Jordan worked?", [], "Jordan has worked at three companies: Contoso Commerce since 2022, Northwind Logistics from 2018 to 2021 and Fabrikam Finance from 2014 to 2018.", True),
  L("hard-to-quote", False, "Did Jordan use Kafka for the carrier messages?", ["carrier-messages"], "No, Messages to and from carriers ran on Azure Service Bus, not Kafka. Each carrier had its own queue."),
  L("hard-to-quote", False, "Which of the freight map and customs papers used Docker?", ["freight-map", "customs-papers"], "Customs papers did: it ran in Docker containers on Azure Container Apps. Live freight map didn't."),
  # A wrong detail under the right project: neither check is built to see this
  L("wrong-detail", True, "How fast is the nightly import?", ["price-lists"], "In Nightly price lists, Jordan cut the nightly run from six hours to four minutes."),
])
