using AiItDepartment.Core.Reporting;
using AiItDepartment.Core.Security;

namespace AiItDepartment.Core.Compliance;

/// <summary>
/// Readiness checklist for Zimbabwe's Cyber and Data Protection Act [Chapter 12:07] and its regulations.
/// It is a practical guide for small practices, not legal advice.
/// </summary>
public static class DataProtectionChecklist
{
    public const string Disclaimer = "This is a readiness guide, not legal advice. Confirm your obligations with your Data Protection Officer or a lawyer.";

    public static readonly IReadOnlyList<ChecklistItem> Items =
    [
        new("licence", "Licensed with POTRAZ as a data controller", 15,
            "The Cyber and Data Protection Act makes POTRAZ the Data Protection Authority, and organisations that process personal data need its licence.",
            "Apply for a data controller licence with POTRAZ and keep the certificate where an inspector can see it."),
        new("dpo", "A Data Protection Officer is appointed and known to staff", 12,
            "Someone has to own data protection, answer patients' and clients' requests and deal with POTRAZ.",
            "Name a Data Protection Officer (inside the practice or an outside service) and tell staff who it is."),
        new("access", "Patient and client records can only be opened by staff who need them, each with their own login", 12,
            "Shared logins make it impossible to show who looked at or changed a record.",
            "Give every staff member their own account, remove shared passwords and limit records to the roles that need them."),
        new("notice", "A privacy notice tells people what you collect, why, and who sees it", 10,
            "People have a right to know how their information is used.",
            "Put a short privacy notice at reception, on forms and on your website."),
        new("consent", "Consent is recorded where it is needed, especially for health information", 10,
            "Health information is sensitive data and needs a lawful basis, usually consent.",
            "Add a consent line to intake forms and keep the signed copies with the record."),
        new("inventory", "A record of what personal data you hold, where it is stored, and who can see it", 10,
            "You cannot protect, or answer an inspector about, data you do not know you have.",
            "List each system (practice software, email, paper files, phones) and what personal data it holds."),
        new("breach", "A written plan for data breaches, including how to tell POTRAZ and affected people", 10,
            "The Act expects breaches to be reported quickly; a plan avoids panic and missed deadlines.",
            "Write a one-page breach plan: who decides, who calls POTRAZ, how patients are told, and where it is logged."),
        new("retention", "Old records are kept only as long as needed, then securely destroyed", 8,
            "Keeping data forever increases the damage of any breach.",
            "Set how long each record type is kept and shred or securely wipe what is past its date."),
        new("processors", "Written agreements with suppliers who handle your data (IT, cloud, labs, billing)", 8,
            "You stay responsible for data your suppliers process for you.",
            "Ask each supplier for a data processing agreement and keep it on file."),
        new("transfers", "You know which data is stored outside Zimbabwe (for example in cloud email) and that it is allowed", 5,
            "Transfers outside Zimbabwe have extra conditions under the Act.",
            "Check where your cloud services store data and record why the transfer is permitted."),
    ];

    public static ChecklistResult Score(IReadOnlyDictionary<string, bool> answers) =>
        ChecklistScoring.Score(Items, answers);

    public static AgentReport ToReport(ChecklistResult result) =>
        ChecklistScoring.ToReport(result, Items, "Data Protection Readiness (Cyber and Data Protection Act)", "data-protection", Disclaimer);
}
