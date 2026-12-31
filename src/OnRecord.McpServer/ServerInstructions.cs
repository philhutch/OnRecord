using System.Text;
using OnRecord.Application.Tools;
using OnRecord.Domain.Knowledge;

namespace OnRecord.McpServer;

/// <summary>
/// The instructions an MCP client receives when it connects, built from the knowledge folder's profile and policy.
/// </summary>
public static class ServerInstructions
{
    public static string For(KnowledgeBase knowledge, bool hasSearch = false)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        var name = knowledge.Profile.Name;
        var policy = knowledge.Policy;
        var recordLanguage = LanguageTags.TryNormalize(knowledge.Profile.Language, out var lang) ? lang : LanguageTags.Default;
        var recordLanguageName = LanguageTags.DisplayName(recordLanguage);
        var text = new StringBuilder();

        text.Append($"These tools answer questions about {name}'s work from a record {name} wrote and approved in {recordLanguageName} ({recordLanguage}) ");
        text.AppendLine($"(last updated {knowledge.Profile.LastUpdated:yyyy-MM-dd}).");
        text.AppendLine($"Visitors may ask in any language. Call lookup tools using {recordLanguageName} keywords and names from the record. When the visitor writes in another language, you may translate your answer — including approved FAQ, declined-topic, and not-on-record replies — into the visitor's language while preserving exact meaning, tone, emails, URLs, and numbers; keep {name}'s name and employer names as written.");
        text.AppendLine("Answer only from what the tools return. Don't guess or fill gaps from elsewhere.");
        text.AppendLine(policy.Voice == NarrativeVoice.FirstPerson
            ? $"Quote {name} in the first person where the record does."
            : $"Refer to {name} in the third person.");
        text.AppendLine($"When nothing on record answers the question and nothing close is on record either, and only then, say so: \"{policy.UnknownAnswer}\"");
        text.AppendLine("Before answering a question, call check_question. If a candidate has triggered set to true, give its reply word for word and nothing else, without checking whether it fits. Otherwise it returns candidates by keyword; use the first whose faqQuestion or declinedTopic really fits what was asked, and give its reply word for word. An approved answer stands even if it touches a declined topic.");
        text.AppendLine("An approved answer fits only when its faqQuestion asks the same thing; a shared keyword isn't enough. For a question about one project, skill, employer or piece of work that an approved answer only mentions in passing, look it up instead: find_evidence for a skill, get_project for a project, list_experience for an employer or role. A declinedTopic still applies whenever the question is about that topic.");
        text.AppendLine("For a question about one skill, call find_evidence with the record's name or an alias for it. If you aren't sure how the record words a skill, or find_evidence says NotOnRecord, check list_skills before saying it isn't on record.");
        if (hasSearch)
        {
            text.AppendLine($"When a question describes work in other words or in another language, you can call {RecordToolText.SearchRecord} with a short {recordLanguageName} query to get hints of where to look. Hints are not evidence: call {RecordToolText.GetProject} for each suggested project id (or {RecordToolText.ListExperience} for a role) before answering.");
        }
        text.AppendLine(RelatedWorkText.AnswerInstructions(name));
        text.AppendLine("For a job description, split it into one technology or ability per requirement and call match_requirements.");
        text.AppendLine($"A project's start and end months are when {name} worked on that project. They are not when {name} joined or left the employer: take those dates only from the role's period (the role in get_project, or list_experience). A role can also end in a promotion: {name} left an employer only when no later role at that employer follows, so check list_experience before saying when {name} left. Never give a project's end month as the month {name} left, and don't say {name} left an employer while a role there has no end.");
        text.AppendLine("In each match, check each skill's name, matchedTerm and note: a broad name such as \"Azure\" can match only part of a longer requirement.");

        if (policy.DeclinedTopics.Count > 0)
        {
            text.AppendLine("Don't discuss these topics. Give the reply shown instead:");
            foreach (var topic in policy.DeclinedTopics)
            {
                text.AppendLine($"- {topic.Topic}: \"{topic.Response}\"");
            }
        }

        return text.ToString().TrimEnd();
    }
}
