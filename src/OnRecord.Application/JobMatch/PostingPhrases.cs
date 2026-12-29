namespace OnRecord.Application.JobMatch;

/// <summary>
/// The fixed lists behind <see cref="PostingReader"/>, looked up in <see cref="PostingLine.Words"/>: lower case, no hyphens, no
/// short forms. They hold the words that postings in general use, and no skill or product.
/// </summary>
internal static class PostingPhrases
{
    /// <summary>Words that can be in any heading and don't tell its kind.</summary>
    public static readonly HashSet<string> HeadingFiller = Words("""
        a about added additional all an and applicant applicants are as at basic be by can candidate candidates considered core critical
        current details essential even following for from general here how i if ideal important in include included includes is it its key
        list main mandatory me minimum more most my necessary non now of on or other our person personal please points poster primary ready
        related relevant section should some specific succeed success successful table that the their these they this to today top total us
        use used using we what who will willing with would you your
        """);

    public static readonly HashSet<string> RequiredHeading = Words("""
        abilities ability attributes background bring capabilities certificates certification certifications characteristics
        competence competences competencies competency credentials criteria education educational environment experience
        experiences expertise framework frameworks have haves knowledge language languages licence licences license licenses
        looking must need needed needs prerequisite prerequisites professional proficiencies profile qualification
        qualifications qualify qualities require required requirement requirements requires seeking skill skills skillset
        skillsets soft stack stacks strengths tech technical technologies technology tool toolbox tooling tools toolkit traits
        """);

    public static readonly HashSet<string> NiceToHaveHeading = Words("""
        advantage advantageous advantages asset assets beneficial better bonus desirable desired good great nice optional plus pluses
        plusses preferable preferably preference preferences preferred
        """);

    public static readonly HashSet<string> DutiesHeading = Words("""
        accountabilities accountability achieve activities assignment build challenge challenges contribute contribution contributions
        daily day deliverables description do doing duties duty full function functions goals impact job jobs make mission objectives
        opportunity overview own position project projects purpose responsibilities responsibility responsible role roles scope summary
        task tasks work working
        """);

    /// <summary>What job sites put beside a posting. "Location: Vancouver" is skipped without ending the list it is in.</summary>
    public static readonly HashSet<string> Fact = Words("""
        arrangement base category client closing company compensation contact contract date dates department duration employer
        employment hourly hours id industries industry length level location locations number openings pay posted range rate reference
        relocation req requisition salary schedule seniority setting shift sponsorship start status term terms title travel type types visa
        wage
        """);

    /// <summary>A line of only these is such a fact without its name: "Full-time, permanent", "Hybrid".</summary>
    public static readonly HashSet<string> SetUp =
        Words("contract freelance full fully hybrid office onsite part permanent remote remotely site temporary time");

    /// <summary>Everything else that has a heading of its own: the company, the benefits, how to apply, legal statements.</summary>
    public static readonly HashSet<string> OtherHeading = [.. Fact, .. Words("""
        accessibility accommodation accommodations application applications apply applying belonging benefit benefits commitment culture
        disclaimer diversity eeo equal equality equity expect gain get hiring inclusion interested interview join joining learn love next
        offer offering offers package perk perks process receive remuneration report reward rewards save share similar statement step steps
        story values vision why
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
        ["about you"] = SectionKind.Required,
        ["a bit about you"] = SectionKind.Required,
        ["ideal candidate"] = SectionKind.Required,
        ["the ideal candidate"] = SectionKind.Required,
        ["our ideal candidate"] = SectionKind.Required,
        ["who should apply"] = SectionKind.Required,
        ["what it takes"] = SectionKind.Required,
        ["what we expect"] = SectionKind.Required,
        ["what we expect from you"] = SectionKind.Required,
        ["what sets you apart"] = SectionKind.NiceToHave,
        ["what success looks like"] = SectionKind.Duties,
        ["the impact you will have"] = SectionKind.Duties,
        ["job profile"] = SectionKind.Duties,
        ["role profile"] = SectionKind.Duties,
        ["us"] = SectionKind.Other,
        ["about us"] = SectionKind.Other,
        ["who we are"] = SectionKind.Other,
        ["what we do"] = SectionKind.Other,
        ["what we bring"] = SectionKind.Other,
        ["how we work"] = SectionKind.Other,
        ["our mission"] = SectionKind.Other,
        ["our team"] = SectionKind.Other,
        ["the team"] = SectionKind.Other,
        ["your team"] = SectionKind.Other,
        ["meet the team"] = SectionKind.Other,
        ["what is in it for you"] = SectionKind.Other,
        ["company profile"] = SectionKind.Other,
        ["experience level"] = SectionKind.Other,
        ["location requirements"] = SectionKind.Other,
        ["travel requirements"] = SectionKind.Other,
        ["recruitment process"] = SectionKind.Other,
        ["selection process"] = SectionKind.Other,
        ["additional information"] = SectionKind.Other,
        ["other information"] = SectionKind.Other,
        ["more information"] = SectionKind.Other,
        ["privacy notice"] = SectionKind.Other,
        ["show more"] = SectionKind.Other,
        ["show less"] = SectionKind.Other,
        ["people also viewed"] = SectionKind.Other,
    };

    /// <summary>How a heading starts when the rest of it is a name: "About Contoso", "Life at Contoso", "What is Contoso?".</summary>
    public static readonly string[] OtherHeadingStart = ["about", "why", "life at", "working at", "what is", "who is"];

    /// <summary>
    /// What a line says that leads into a list in other words than a heading, such as "Here's who we're looking for:". The first
    /// kind with a phrase in the line counts.
    /// </summary>
    public static readonly (SectionKind Kind, string[] Phrases)[] LeadIns =
    [
        (SectionKind.NiceToHave,
        [
            "nice to have", "good to have", "great to have", "bonus", "asset", "a plus", "plus if", "preferred", "preference", "desirable",
            "advantage", "extra", "even better", "not required", "optional", "ideally", "stand out",
        ]),
        (SectionKind.Required, ["if you"]),
        (SectionKind.Other,
        [
            "we offer", "you get", "you will get", "you will receive", "you will enjoy", "you will love", "you will find", "can expect",
            "benefits", "perks", "in return", "in it for you", "opportunity to", "chance to", "to apply", "hiring process", "interview process",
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

    /// <summary>The requirement words. A line outside the requirements has to have one.</summary>
    public static readonly string[] Requirement =
    [
        "experience", "years", "yrs", "must", "need", "needs", "needed", "require", "requires", "required", "knowledge", "skill", "skills",
        "skilled", "proficient", "proficiency", "familiar", "familiarity", "expert", "expertise", "understanding", "ability to", "able to",
        "an asset", "a plus", "a bonus", "bonus points", "nice to have", "preferred", "preference", "desirable", "ideally", "degree", "diploma",
        "bachelors", "masters in", "certification", "certified", "certificate", "background in", "comfortable", "hands on", "track record",
        "looking for", "you have", "you will have", "you bring", "you know", "you are", "well versed", "competent", "fluent", "fluency",
        "entitled to work", "authorized to work", "authorised to work", "eligible to work", "clearance", "passionate about", "willing to",
        "willingness to", "exposure to",
    ];

    /// <summary>Makes one line a nice-to-have, unless it also has one of <see cref="Must"/>.</summary>
    public static readonly string[] NiceToHave =
    [
        "a plus", "a big plus", "a strong plus", "a bonus", "an advantage", "advantageous", "beneficial", "desirable", "good to have",
        "great to have", "ideally", "nice to have", "optional", "preferable", "preferably", "preference", "preferred",
    ];

    public static readonly string[] Must = ["must", "required", "mandatory"];

    public static readonly string[] NotRequired = ["not essential", "not required", "not a must"];

    public static readonly string[] Benefits =
    [
        "401 k", "401k", "allowance", "benefits", "bonus plan", "career development", "career growth", "days off", "dental", "discounts",
        "equity package", "extended health", "flexible hours", "flexible schedule", "flexible work", "flexible working", "free lunch",
        "growth opportunities", "gym", "health care", "health insurance", "health plan", "home office", "hybrid work", "hybrid working",
        "learning budget", "life insurance", "lunches", "maternity", "paid holidays", "paid time off", "parental leave", "parking",
        "pension", "profit sharing", "pto", "remote first", "remote work", "remote working", "retirement", "rrsp", "salaries", "salary",
        "share options", "sick days", "sick leave", "snacks", "social events", "stock option", "stock options", "team events", "time off",
        "training budget", "tuition", "vacation", "vision care", "wellness", "work from home", "work life balance",
    ];

    /// <summary>Pay, how to apply and legal statements, which often close a posting without a heading.</summary>
    public static readonly string[] Closing =
    [
        "an hour", "annual bonus", "base pay", "commensurate", "compensation", "hourly rate", "pay range", "pay rate", "per annum",
        "per hour", "performance bonus", "signing bonus",

        "agencies", "all of the requirements", "all the requirements", "apply anyway", "apply by", "apply directly", "apply here", "apply now",
        "apply online", "apply through", "apply today", "apply via", "background check", "background checks", "call me", "call us",
        "contact me", "contact us", "cover letter", "criminal record", "email me", "email us", "email your", "encouraged to apply",
        "every box", "every requirement", "for your interest", "hear from you", "only selected", "only shortlisted", "only those",
        "phone calls", "please apply", "reference checks", "still apply", "to apply", "unsolicited", "we thank", "welcome to apply",
        "will be contacted", "you to apply", "your cv", "your resume",

        "accommodation", "accommodations", "diverse", "diversity", "equal employment", "equal opportunity", "inclusion", "inclusive",
        "protected veteran", "regardless of", "without regard to",
    ];

    /// <summary>
    /// Shows that a word of <see cref="Benefits"/> or <see cref="Closing"/> is what the work is about: "experience with pension
    /// systems".
    /// </summary>
    public static readonly string[] SubjectOfTheWork =
    [
        "background in", "degree in", "experience in", "experience managing", "experience with", "experience working", "expertise in",
        "expertise with", "familiar with", "familiarity with", "knowledge of", "proficiency in", "proficient in", "proficient with",
        "understanding of", "worked with",
    ];

    /// <summary>Words that make an amount of money pay, and not a budget that someone managed.</summary>
    public static readonly string[] Pay =
    [
        "annual", "annually", "base", "bonus", "cad", "compensation", "eur", "gbp", "hour", "hourly", "hr", "ote", "pay", "range", "rate",
        "salary", "usd", "year", "yearly",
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
