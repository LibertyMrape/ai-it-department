using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AiItDepartment.Core.Sizing;

public sealed record ConnectivityPlan(
    string Id,
    string Name,
    string Technology,
    double DownMbps,
    double UpMbps,
    decimal MonthlyPrice,
    double? DataCapGb,
    int TypicalLatencyMs,
    bool Sla);

public sealed record CloudBundle(
    string Id,
    string Name,
    int MaxUsers,
    decimal PricePerUser,
    decimal BasePrice,
    int StorageGbPerUser,
    int BackupGb,
    bool IncludesEmail,
    bool IncludesDeviceManagement);

/// <summary>Configurable catalogue of internet plans and cloud bundles (loaded from JSON).</summary>
public sealed class PlanCatalogue
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public string Currency { get; init; } = "USD";
    public string? Notes { get; init; }
    public IReadOnlyList<ConnectivityPlan> Connectivity { get; init; } = [];
    public IReadOnlyList<CloudBundle> CloudBundles { get; init; } = [];

    public static PlanCatalogue FromJson(string json)
    {
        var catalogue = JsonSerializer.Deserialize<PlanCatalogue>(json, JsonOptions)
            ?? throw new InvalidDataException("Plan catalogue JSON was empty.");
        if (catalogue.Connectivity.Count == 0)
        {
            throw new InvalidDataException("Plan catalogue must contain at least one connectivity plan.");
        }

        return catalogue;
    }

    public static PlanCatalogue FromFile(string path) => FromJson(File.ReadAllText(path));

    /// <summary>Loads the catalogue shipped with the library (embedded resource).</summary>
    public static PlanCatalogue LoadDefault()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AiItDepartment.Core.plans.json")
            ?? throw new InvalidOperationException("Embedded plans.json not found.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    /// <summary>Loads from <paramref name="path"/> if it exists, otherwise the embedded default.</summary>
    public static PlanCatalogue LoadOrDefault(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? FromFile(path) : LoadDefault();
}
