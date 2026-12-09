using SurveyJsAspNetCore.Demo;

namespace SurveyJsAspNetCore.Tests;

/// <summary>
/// The server regions call Integration/ for the plumbing, but they keep the comments about the pitfalls that corrupt
/// SurveyJS data, because the docs and the step pages show only the regions. The texts are PHP's DisplayedRegionsTest
/// (the meta prompt's "The comments a test checks"), with this platform's code for the PHP part.
/// </summary>
public sealed class DisplayedRegionsTests
{
    private const string RawBody = "Decode the raw body so that empty JSON objects stay objects";

    private const string Decode = "StoredJson.ReadBodyAsync(request)";

    private static string Region(string path, string id) =>
        CodePanel.RegionsIn(ExamplePagesTests.Root, path).Single(region => region.Id == id).Code;

    public static TheoryData<string, string, string[]> Pitfalls => new()
    {
        { "save-response.server", "Endpoints/SaveResponse.cs", [RawBody, Decode] },
        { "load-definition-variables-data.server", "Endpoints/LoadDefinitionVariablesData.cs", ["Return an empty JSON object when there are no saved answers", "new JsonObject()"] },
        { "resume-progress.server", "Endpoints/ResumeProgress.cs", [RawBody, Decode] },
        { "store-files.server", "Endpoints/StoreFiles.cs", ["Use a generated storage key and keep the original filename as metadata"] },
        { "store-files.download", "Endpoints/StoreFiles.cs", ["Use the same status for missing and inaccessible files to conceal their existence", "404", "nosniff", "sandbox"] },
        { "relational-storage.server", "Endpoints/RelationalStorage.cs", [RawBody, Decode] },
        { "dashboard.server", "Endpoints/Dashboard.cs", ["Reuse the stored JSON text when returning answers alone"] },
        { "creator-load-save.server", "Endpoints/CreatorLoadSave.cs", [RawBody, Decode] },
        { "variable-presets.server", "Endpoints/VariablePresets.cs", [RawBody, Decode] },
        { "validate-response.server", "Endpoints/ValidateResponse.cs", [RawBody, Decode, "An empty JSON object is the validator's success result"] },
        { "lint-definition.server", "Endpoints/LintDefinition.cs", [RawBody, Decode] },
        { "records-query.server", "Endpoints/RecordsQuery.cs", ["Use the order ID to break ties", "Count all matching orders before taking a page"] },
        { "records-query.filter", "Integration/FilterTree.cs", ["Include null values in negated comparisons", "Apply trimmed, case-insensitive text equality"] },
        { "records-edit.server", "Endpoints/RecordsEdit.cs", ["Return the saved order so that the matrix can use its assigned ID", "Update only the fields sent by the client"] },
    };

    [Theory]
    [MemberData(nameof(Pitfalls))]
    public void TheRegionKeepsItsPitfallComments(string id, string path, string[] texts)
    {
        var code = Region(path, id);
        foreach (var text in texts)
        {
            Assert.True(code.Contains(text, StringComparison.Ordinal), $"sjs:{id} lost: {text}");
        }
    }

    /// <summary>
    /// The pitfalls of this platform: the inline-script escaping of Option A, the antiforgery opt-out, the update that
    /// must track the order it loads (SurveyDb doesn't track by default), and the filter values EF Core binds as
    /// parameters (Bound reads them from an object, as a closure would).
    /// </summary>
    [Fact]
    public void TheAspNetPitfallsAreInTheRegions()
    {
        Assert.Contains("@Json.Serialize()", Region("Pages/Examples/LoadDefinitionVariablesData.cshtml.cs", "load-definition-variables-data.embed"));
        Assert.Contains("DisableAntiforgery", Region("Endpoints/StoreFiles.cs", "store-files.server"));
        Assert.Contains("AsTracking()", Region("Endpoints/RecordsEdit.cs", "records-edit.server"));
        var filter = Region("Integration/FilterTree.cs", "records-query.filter");
        Assert.Contains("Bound(", filter);
        Assert.DoesNotContain("Expression.Constant(c.Value", filter);
    }
}
