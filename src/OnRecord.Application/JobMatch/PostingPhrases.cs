namespace OnRecord.Application.JobMatch;

/// <summary>
/// The fixed lists behind <see cref="PostingReader"/>, looked up in <see cref="PostingLine.Words"/>: lower case, no hyphens, no
/// short forms. They hold the words that postings in general use, and no skill or product.
/// </summary>
internal static class PostingPhrases
{
    /// <summary>Words that can be in any heading and don't tell its kind.</summary>
    public static readonly HashSet<string> HeadingFiller = Words("""
        a about added additional all an and applicant applicants are area areas as at basic be but by can candidate candidates
        considered core critical current details does else employee essential estimated even expected following for from general got hard
        here how i ideal if important in include included includes is it its key kind like list main mandatory me minimum more
        most my necessary new non not now of on or other our person personal please points poster primary professional program
        ready related relevant section should some specific succeed success successful table that the their these they this to
        today top total us use used using we what who will willing with would you your
        """);

    public static readonly HashSet<string> RequiredHeading = Words("""
        abilities ability attributes background bring capabilities certificates certification certifications characteristics clearance
        competence competences competencies competency credentials criteria education educational environment experience
        experiences expertise framework frameworks have haves knowledge language languages licence licences license licenses licensing look
        looking must need needed needs prerequisite prerequisites proficiencies profile qualification
        qualifications qualify qualities require required requirement requirements requires seeking skill skills skillset
        skillsets soft stack stacks strengths takes tech technical technologies technology tool toolbox tooling tools toolkit traits
        """);

    public static readonly HashSet<string> NiceToHaveHeading = Words("""
        advantage advantageous advantages asset assets beneficial better bonus desirable desired good great nice optional plus pluses
        plusses preferable preferably preference preferences preferred
        """);

    /// <summary>What makes a heading with one of the words above the heading of both lists: "Essential and desirable skills".</summary>
    public static readonly string[] RequiredBesideNiceToHave =
        ["basic", "essential", "mandatory", "minimum", "must", "required", "requirements and"];

    /// <summary>
    /// The words for a nice-to-have that are only about one with "have" or "if": "Good to have", "Even better if you", but not "Good
    /// working environment".
    /// </summary>
    public static readonly HashSet<string> Praise = Words("better good great");

    public static readonly HashSet<string> DutiesHeading = Words("""
        accountabilities accountability achieve activities assignment build challenge challenges contribute contribution contributions
        daily day deliver deliverables description do doing duties duty full function functions goals impact job jobs make mission objectives
        opportunity overview own position project projects purpose responsibilities responsibility responsible role roles scope summary
        task tasks vacancy value work working
        """);

    /// <summary>What job sites put beside a posting. "Location: Seattle" is skipped without ending the list it is in.</summary>
    public static readonly HashSet<string> Fact = Words("""
        annual arrangement base category client closing company compensation contact contract country date dates department duration employer
        employment hourly hours id industries industry length level location locations notice number openings pay period posted range rate
        reference relocation req requisition salary schedule scheduled seniority setting shift sponsorship start status term terms title
        transparency travel type types visa wage weekly
        """);

    /// <summary>A line of only these is such a fact without its name: "Full-time, permanent", "Hybrid".</summary>
    public static readonly HashSet<string> SetUp =
        Words("contract freelance full fully hybrid office onsite part permanent remote remotely site temporary time");

    /// <summary>What such a line can be about: "Contract position", "This is a permanent role".</summary>
    public static readonly HashSet<string> Job = Words("job position role work");

    /// <summary>Everything else that has a heading of its own: the company, the benefits, how to apply, legal statements.</summary>
    public static readonly HashSet<string> OtherHeading = [.. Fact, .. Words("""
        accessibility accommodation accommodations application applications apply applying believe belonging benefit benefits career
        commitment conditions culture disclaimer diversity eeo equal equality equity expect gain get growth hiring inclusion interested
        interview join joining learn love next offer offering offers opportunities package perk perks policy privacy process receive
        recruiter recruitment remuneration report reward rewards save share similar stages statement step steps story values vision why
        """)];

    public static readonly HashSet<string> AllHeadings = [.. RequiredHeading, .. NiceToHaveHeading, .. DutiesHeading, .. OtherHeading];

    /// <summary>Whole headings that their words alone would put in the wrong place, or nowhere.</summary>
    public static readonly Dictionary<string, SectionKind> Headings = new(StringComparer.Ordinal)
    {
        ["you"] = SectionKind.Required,
        ["you are"] = SectionKind.Required,
        ["who you are"] = SectionKind.Required,
        ["who are you"] = SectionKind.Required,
        ["is this you"] = SectionKind.Required,
        ["does this describe you"] = SectionKind.Required,
        ["does this sound like you"] = SectionKind.Required,
        ["sound like you"] = SectionKind.Required,
        ["about you"] = SectionKind.Required,
        ["all about you"] = SectionKind.Required,
        ["more about you"] = SectionKind.Required,
        ["a bit about you"] = SectionKind.Required,
        ["a little about you"] = SectionKind.Required,
        ["ideal candidate"] = SectionKind.Required,
        ["the ideal candidate"] = SectionKind.Required,
        ["our ideal candidate"] = SectionKind.Required,
        ["candidate specification"] = SectionKind.Required,
        ["the candidate"] = SectionKind.Required,
        ["the successful candidate"] = SectionKind.Required,
        ["the right candidate"] = SectionKind.Required,
        ["the person"] = SectionKind.Required,
        ["the right person"] = SectionKind.Required,
        ["person specification"] = SectionKind.Required,
        ["who should apply"] = SectionKind.Required,
        ["essential"] = SectionKind.Required,
        ["essentials"] = SectionKind.Required,
        ["the essentials"] = SectionKind.Required,
        ["mandatory"] = SectionKind.Required,
        ["expectations"] = SectionKind.Required,
        ["our expectations"] = SectionKind.Required,
        ["we expect"] = SectionKind.Required,
        ["we expect from you"] = SectionKind.Required,
        ["what we expect"] = SectionKind.Required,
        ["what we need to see"] = SectionKind.Required,
        ["what we want to see"] = SectionKind.Required,
        ["what we would like to see"] = SectionKind.Required,
        ["what we would love to see"] = SectionKind.Required,
        ["what we expect from you"] = SectionKind.Required,
        ["what we will expect from you"] = SectionKind.Required,
        ["what do we expect from you"] = SectionKind.Required,
        ["english level"] = SectionKind.Required,
        ["what sets you apart"] = SectionKind.NiceToHave,
        ["what will set you apart"] = SectionKind.NiceToHave,
        ["what success looks like"] = SectionKind.Duties,
        ["the impact you will have"] = SectionKind.Duties,
        ["what you will get to do"] = SectionKind.Duties,
        ["you will"] = SectionKind.Duties,
        ["job profile"] = SectionKind.Duties,
        ["role profile"] = SectionKind.Duties,
        ["us"] = SectionKind.Other,
        ["about us"] = SectionKind.Other,
        ["we are"] = SectionKind.Other,
        ["who we are"] = SectionKind.Other,
        ["who are we"] = SectionKind.Other,
        ["what we do"] = SectionKind.Other,
        ["what we bring"] = SectionKind.Other,
        ["what we provide"] = SectionKind.Other,
        ["we provide"] = SectionKind.Other,
        ["we have"] = SectionKind.Other,
        ["what we have"] = SectionKind.Other,
        ["what we have for you"] = SectionKind.Other,
        ["what we have to offer"] = SectionKind.Other,
        ["we propose"] = SectionKind.Other,
        ["how we work"] = SectionKind.Other,
        ["our mission"] = SectionKind.Other,
        ["team"] = SectionKind.Other,
        ["the team"] = SectionKind.Other,
        ["our team"] = SectionKind.Other,
        ["your team"] = SectionKind.Other,
        ["project team"] = SectionKind.Other,
        ["about the team"] = SectionKind.Other,
        ["about our team"] = SectionKind.Other,
        ["meet the team"] = SectionKind.Other,
        ["join our team"] = SectionKind.Other,
        ["customer"] = SectionKind.Other,
        ["our customer"] = SectionKind.Other,
        ["about the customer"] = SectionKind.Other,
        ["what is in it for you"] = SectionKind.Other,
        ["personal development"] = SectionKind.Other,
        ["professional development"] = SectionKind.Other,
        ["personal and professional development"] = SectionKind.Other,
        ["career development"] = SectionKind.Other,
        ["social package"] = SectionKind.Other,
        ["work environment"] = SectionKind.Other,
        ["working environment"] = SectionKind.Other,
        ["company profile"] = SectionKind.Other,
        ["experience level"] = SectionKind.Other,
        ["location requirements"] = SectionKind.Other,
        ["travel requirements"] = SectionKind.Other,
        ["physical demands"] = SectionKind.Other,
        ["physical requirements"] = SectionKind.Other,
        ["selection process"] = SectionKind.Other,
        ["technical interview"] = SectionKind.Other,
        ["technical recruiter"] = SectionKind.Other,
        ["additional details"] = SectionKind.Other,
        ["additional information"] = SectionKind.Other,
        ["important information"] = SectionKind.Other,
        ["other information"] = SectionKind.Other,
        ["more information"] = SectionKind.Other,
        ["show more"] = SectionKind.Other,
        ["show less"] = SectionKind.Other,
        ["people also viewed"] = SectionKind.Other,
    };

    /// <summary>How a heading starts when the rest of it is a name: "About Contoso", "Life at Contoso", "What is Contoso?".</summary>
    public static readonly string[] OtherHeadingStart = ["about", "why", "life at", "working at", "what is", "who is", "notice to", "statement to"];

    /// <summary>
    /// What a line says that leads into a list in other words than a heading, such as "Here's who we're looking for:". The first
    /// kind with a phrase in the line counts.
    /// </summary>
    public static readonly (SectionKind Kind, string[] Phrases)[] LeadIns =
    [
        (SectionKind.NiceToHave,
        [
            "nice to have", "good to have", "great to have", "bonus", "asset", "a plus", "plus if", "preferred", "preference", "desirable",
            "advantage", "extra", "even better", "not required", "optional", "ideally", "stand out", "would help", "it helps", "helpful",
        ]),
        (SectionKind.Required, ["if you are", "if you can", "if you enjoy", "if you have", "if you know", "if you like", "if you love"]),
        (SectionKind.Other,
        [
            "offers", "we offer", "we propose", "we provide", "you get", "you will get", "you will receive", "you will enjoy", "you will love",
            "you will find", "can expect", "with us you", "benefits", "perks", "in return", "in it for you", "opportunity to", "chance to",
            "improve your", "develop your", "grow your", "to apply", "hiring process", "interview process",
        ]),
        (SectionKind.Required,
        [
            "you have", "you will have", "candidate will have", "candidates will have", "should have", "you bring", "you will bring", "you need",
            "you will need", "you must", "must have", "you possess", "looking for", "seeking", "requirements", "require", "required",
            "qualifications", "competencies", "attributes", "skills", "experience", "experienced", "knowledge", "proficiency", "ideal candidate",
            "what it takes", "fit for", "be successful", "to succeed", "we need", "we expect", "expected", "technologies", "tech stack",
        ]),
        (SectionKind.Duties, ["you will", "responsibilities", "responsible for", "duties", "tasks", "in this role", "daily basis", "day to day"]),
    ];

    /// <summary>A lead-in that belongs to the list it is in: "At least two of the following:".</summary>
    public static readonly string[] SameList =
        ["such as", "including", "includes", "for example", "following", "at least", "one of", "some of", "any of", "these"];

    /// <summary>What a line above a list can ask for itself: "Experience (five years)", "Education (B.Sc.)".</summary>
    public static readonly string[] Credentials =
    [
        "b a in", "b s in", "b sc", "ba in", "bachelor", "bachelors", "bs in", "bsc", "certified", "degree", "diploma", "fluent", "m s in",
        "m sc", "masters", "mba", "ms in", "msc", "ph d", "phd", "years", "years+", "yoe", "yrs", "yrs+",
    ];

    /// <summary>The requirement words. A line outside the requirements has to have one.</summary>
    public static readonly string[] Requirement =
    [
        .. Credentials, "experience", "must", "mandatory", "need", "needs", "needed", "require", "requires", "required", "knowledge", "skill",
        "skills", "skilled", "proficient", "proficiency", "familiar", "familiarity", "expert", "expertise", "understanding", "ability to",
        "able to", "an asset", "a plus", "a bonus", "bonus points", "nice to have", "preferred", "preference", "desirable", "ideally",
        "certification", "certificate", "background in", "comfortable", "hands on", "track record", "looking for", "you have", "you will have",
        "you bring", "you know", "you are", "well versed", "competent", "fluency", "entitled to work", "authorized to work",
        "authorised to work", "eligible to work", "clearance", "passionate about", "willing to", "willingness to", "exposure to", "like to see",
    ];

    /// <summary>
    /// Words of a remark, which a list of names doesn't have: "Please Read This, Then Apply". But "any of these: Java, Go" and "we use Java,
    /// Go" are lists.
    /// </summary>
    public static readonly string[] Remark = ["please", "that", "this", "you", "your"];

    /// <summary>Makes one line a nice-to-have, unless one of <see cref="Must"/> says otherwise.</summary>
    public static readonly string[] NiceToHave =
    [
        "a plus", "advantageous", "be helpful", "beneficial", "better if", "bonus points", "but it helps", "desirable", "good if",
        "good to have", "great if", "great to have", "ideally", "is helpful", "it helps if", "nice if", "nice to have", "optional",
        "preferable", "preferably", "preference", "preferred", "would help",
    ];

    /// <summary>Makes one line a requirement, also when it is among the nice-to-haves.</summary>
    public static readonly string[] Must = ["must", "required", "mandatory", "non negotiable", "not optional"];

    /// <summary>Makes a heading one for nice-to-haves: "Other skills (not required)".</summary>
    public static readonly string[] NotRequired = ["not a must", "not essential", "not mandatory", "not necessary", "not needed", "not required"];

    public static readonly string[] Benefits =
    [
        "401 k", "401k", "allowance", "benefits", "bonus plan", "bonuses", "bureaucracy", "career development", "career growth",
        "comfortable office", "company events", "competitive pay", "competitive rate", "competitive remuneration", "corporate events", "days off",
        "dental", "discounts", "educational budget", "english classes", "english courses", "english lessons", "equity package", "extended health",
        "flexible hours", "flexible schedule", "flexible start", "flexible work", "flexible working", "free lunch", "friendly atmosphere",
        "friendly environment", "friendly team", "gifts", "growth opportunities", "gym", "health care", "health insurance", "health plan",
        "home office", "hybrid work", "hybrid working", "language classes", "language courses", "learning budget", "life insurance",
        "long term employment", "lunches", "massage", "maternity", "medical insurance", "official employment", "paid holidays", "paid sick",
        "paid time off", "parental leave", "parking", "pension", "personal growth", "professional growth", "profit sharing", "pto",
        "public holidays", "referral program", "remote first", "remote friendly", "remote work", "remote working", "retirement", "rrsp",
        "salaries", "salary", "share options", "sick days", "sick leave", "sick leaves", "snacks", "social events", "stock option",
        "stock options", "team building activities", "team building events", "team buildings", "team events", "time off", "training budget",
        "tuition", "vacation", "vacations", "vision care", "wellness", "work from home", "work life balance",
    ];

    /// <summary>
    /// Behind one of <see cref="Benefits"/> or <see cref="OtherHeading"/>, they make it what the work is about: "pension software",
    /// "hiring experience".
    /// </summary>
    public static readonly string[] Field =
        ["background", "domain", "experience", "expertise", "industry", "knowledge", "sector", "skills", "software", "systems"];

    /// <summary>How a line starts that says what the job gives, not what it takes.</summary>
    public static readonly string[] Offered =
        ["a chance", "an opportunity", "chance to", "opportunities", "opportunity", "possibilities", "possibility", "the chance", "the opportunity"];

    /// <summary>Pay, how to apply and legal statements, which often close a posting without a heading.</summary>
    public static readonly string[] Closing =
    [
        "an hour", "annual bonus", "base pay", "commensurate", "compensation", "hourly rate", "pay range", "pay rate", "per annum", "per hour",
        "performance bonus", "signing bonus",

        "accept applications", "accepting applications", "agencies", "all of the requirements", "all the requirements", "application deadline",
        "apply anyway", "apply by", "apply directly", "apply here", "apply now", "apply online", "apply through", "apply today", "apply via",
        "background check", "background checks", "before applying", "before you apply", "call me", "call us", "contact me", "contact us",
        "cover letter", "criminal record", "email me", "email us", "email your", "encouraged to apply", "every box", "every requirement",
        "for your interest", "get in touch", "hear from you", "if interested", "if you are interested", "learn more about", "let me know",
        "let us know", "only selected", "only shortlisted", "only those", "phone calls", "please apply", "please read", "reference checks",
        "still apply", "to apply", "unsolicited", "we thank", "welcome to apply", "will be contacted", "you to apply", "your cv", "your resume",

        "accommodation", "accommodations", "diverse", "diversity", "equal employment", "equal opportunities", "equal opportunity", "inclusion",
        "inclusive", "protected veteran", "regardless of", "without regard to",
    ];

    /// <summary>
    /// Shows that a word of <see cref="Benefits"/> or <see cref="Closing"/> is what the work is about: "experience with pension
    /// systems".
    /// </summary>
    public static readonly string[] SubjectOfTheWork =
    [
        "background in", "degree in", "experience in", "experience managing", "experience with", "experience working", "expertise in",
        "expertise with", "familiar with", "familiarity with", "knowledge of", "proficiency in", "proficient in", "proficient with",
        "understanding of", "worked in", "worked with", "years in",
    ];

    /// <summary>Words that make an amount of money pay, and not a budget that someone managed.</summary>
    public static readonly string[] Pay =
    [
        "annual", "annually", "base", "bonus", "cad", "compensation", "depending on", "eur", "gbp", "hour", "hourly", "hr", "ote", "pay", "range",
        "rate", "salary", "usd", "year", "yearly",
    ];

    /// <summary>How a sentence about the company starts, unless it says what it <see cref="CompanyAsks"/> for.</summary>
    public static readonly string[] AboutTheCompany = ["we", "our"];

    public static readonly string[] CompanyAsks =
        ["ask for", "candidate", "candidates", "expect", "look for", "looking for", "need", "require", "searching for", "seek", "seeking", "want"];

    /// <summary>How a sentence about the job starts. In a list without headings, it takes a requirement word to count.</summary>
    public static readonly string[] AboutTheJob =
        ["as a", "as our", "in this role", "join", "the position", "the role", "this is", "this position", "this role", "you will"];

    private static HashSet<string> Words(string words) =>
        words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
}
