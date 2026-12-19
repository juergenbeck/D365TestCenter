using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D365TestCenter.Core;
using D365TestCenter.Core.Config;
using D365TestCenter.Core.Reporting;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace D365TestCenter.Cli;

/// <summary>
/// B5 (ADR-0008) CLI wiring for <c>import-pack</c>. Imports a suite pack (built by
/// build-pack) into <c>jbe_testcase</c>, idempotently: a record is created if its
/// <c>jbe_testid</c> is new, otherwise updated. Unlike earlier project-specific PowerShell
/// imports it writes <c>jbe_documentation</c> too, so the documentation lands in one step
/// (sync-docs becomes redundant). The pack parsing and field building are pure/testable;
/// only the create/update touches Dataverse.
/// </summary>
public static class ImportPack
{
    public const string DocumentationField = "jbe_documentation";   // Dataverse column
    const string PackDocProperty = "documentation";                  // pack test-case property

    public sealed class ImportSummary
    {
        public int Created { get; set; }
        public int Updated { get; set; }
        public List<string> Ids { get; } = new();
    }

    /// <summary>
    /// The pack cannot be imported as a whole: no test cases, or test cases without a
    /// testId. Thrown before anything is written, so a wrong pack never ends as a silent
    /// "0 created" with exit code 0 (e.g. a web resource pack with jbe_testid).
    /// </summary>
    public sealed class PackFormatException : Exception
    {
        public PackFormatException(string message) : base(message) { }
    }

    /// <summary>
    /// Checks the whole pack before the first write: at least one test case, and every
    /// test case with a testId (or id). Throws <see cref="PackFormatException"/> otherwise;
    /// names the positions and recognises the web resource format (jbe_testid).
    /// </summary>
    public static void EnsureImportable(IReadOnlyList<JObject> testCases)
    {
        if (testCases.Count == 0)
            throw new PackFormatException(
                "Der Pack enthält keine Testfälle ('testCases' fehlt oder ist leer). Nichts importiert.");

        var missing = testCases
            .Select((tc, i) => (tc, pos: i + 1))
            .Where(x => string.IsNullOrWhiteSpace(x.tc.Value<string>("testId") ?? x.tc.Value<string>("id")))
            .ToList();
        if (missing.Count == 0) return;

        var message = $"{missing.Count} von {testCases.Count} Testfällen ohne 'testId' " +
                      $"(Position {string.Join(", ", missing.Select(m => m.pos))}). Nichts importiert.";
        if (missing.Any(m => m.tc.Property("jbe_testid") != null))
            message += " Der Pack hat das Webressourcen-Format ('jbe_testid'); import-pack erwartet ein " +
                       "Suite-Pack aus build-pack mit 'testId'.";
        throw new PackFormatException(message);
    }

    /// <summary>Reads the pack file and returns its test-case objects. Pure (IO only).</summary>
    public static List<JObject> LoadTestCases(string packFile)
    {
        var root = VerbatimJson.ParseObject(File.ReadAllText(packFile));
        return (root["testCases"] as JArray)?.OfType<JObject>().Select(o => o).ToList()
               ?? new List<JObject>();
    }

    /// <summary>
    /// Builds the <c>jbe_definitionjson</c> for a pack test case: the executable
    /// TestCase JSON the engine deserializes. Maps <c>testId</c> -&gt; <c>id</c> (the engine
    /// model uses "id") and drops the fields that have their own columns
    /// (<c>userStories</c>, <c>documentation</c>). Steps and all other definition fields are kept.
    /// </summary>
    public static string BuildDefinitionJson(JObject testCase)
    {
        var def = (JObject)testCase.DeepClone();
        var testId = def.Value<string>("testId") ?? def.Value<string>("id") ?? "";
        def.Remove("testId");
        foreach (var p in PackBuilder.ColumnBackedProperties) def.Remove(p);
        def["id"] = testId;
        return def.ToString(Formatting.None);
    }

    /// <summary>
    /// Imports the pack into <c>jbe_testcase</c>, matched by <c>jbe_testid</c>:
    /// create when new, update otherwise. Writes title, definition JSON, tags, user
    /// stories, documentation and enabled. Returns counts of created/updated. A pack with no
    /// test cases or a test case without testId is refused as a whole before any write.
    /// </summary>
    public static ImportSummary Import(
        IOrganizationService service, ITestCenterConfig cfg, string packFile, Action<string>? log = null)
        => Import(service, cfg, LoadTestCases(packFile), log);

    /// <summary>
    /// Imports the given test-case objects into <c>jbe_testcase</c> (create/update by
    /// <c>jbe_testid</c>). Same logic as the file-based overload but without IO, so the
    /// create/update contract is unit-testable against a fake service.
    /// </summary>
    public static ImportSummary Import(
        IOrganizationService service, ITestCenterConfig cfg, IReadOnlyList<JObject> testCases, Action<string>? log = null)
    {
        EnsureImportable(testCases);
        var summary = new ImportSummary();

        foreach (var tc in testCases)
        {
            var testId = tc.Value<string>("testId") ?? tc.Value<string>("id");

            var fields = new Dictionary<string, object>
            {
                ["jbe_title"] = tc.Value<string>("title") ?? testId!,
                ["jbe_definitionjson"] = BuildDefinitionJson(tc),
            };
            if (tc["tags"] is JArray tags)
                fields["jbe_tags"] = string.Join(",", tags.Select(t => t.ToString()));
            var userStories = tc.Value<string>("userStories");
            if (!string.IsNullOrWhiteSpace(userStories)) fields["jbe_userstories"] = userStories!;
            var documentation = tc.Value<string>(PackDocProperty);
            if (!string.IsNullOrWhiteSpace(documentation)) fields[DocumentationField] = documentation!;
            AddMetadataFields(tc, fields, log);

            var existingId = FindTestCaseId(service, cfg, testId!);
            if (existingId == null)
            {
                // New test: default to enabled. jbe_enabled is set only here, never on update -
                // the pack carries no enabled flag, so an import must not flip the activation
                // status of an existing test (a deliberately disabled test stays disabled).
                var e = new Entity(cfg.TestCaseEntity) { ["jbe_testid"] = testId, ["jbe_enabled"] = true };
                foreach (var kv in fields) e[kv.Key] = kv.Value;
                service.Create(e);
                summary.Created++;
                log?.Invoke($"  CREATE {testId}  ({fields.Count + 1} Felder)");
            }
            else
            {
                var e = new Entity(cfg.TestCaseEntity, existingId.Value);
                foreach (var kv in fields) e[kv.Key] = kv.Value;
                service.Update(e);
                summary.Updated++;
                log?.Invoke($"  UPDATE {testId}  ({fields.Count} Felder)");
            }
            summary.Ids.Add(testId!);
        }
        return summary;
    }

    /// <summary>
    /// Maps the MVP-3 (ADR-0009 Phase 6a) metadata pack properties onto their dedicated jbe_testcase
    /// columns (A.1 mapping, field names from <see cref="WorkerSchema"/>). Only properties present in
    /// the pack are written - an absent key leaves the existing column untouched, consistent with the
    /// create/update contract (a deliberately set value is not cleared by a later partial pack). The
    /// two int columns parse defensively (a non-numeric value is skipped with a log, never throws); the
    /// lifecycle status maps its keyword to the global OptionSet value.
    /// </summary>
    static void AddMetadataFields(JObject tc, IDictionary<string, object> fields, Action<string>? log)
    {
        AddString(tc, "domaene", WorkerSchema.TcDomain, fields);
        AddString(tc, "verantwortlich", WorkerSchema.TcOwner, fields);
        AddString(tc, "tickets", WorkerSchema.TcTickets, fields);
        AddString(tc, "env_scope", WorkerSchema.TcEnvScope, fields);
        AddString(tc, "zephyr_key", WorkerSchema.TcZephyrKey, fields);
        AddInt(tc, "stufe", WorkerSchema.TcTestLevel, fields, log);
        AddInt(tc, "geschaetzt_min", WorkerSchema.TcEstimatedMinutes, fields, log);

        var status = tc.Value<string>("status");
        if (!string.IsNullOrWhiteSpace(status))
        {
            var code = MapLifecycle(status!);
            if (code.HasValue) fields[WorkerSchema.TcLifecycleStatus] = new OptionSetValue(code.Value);
            else log?.Invoke($"  (unbekannter status '{status}' - {WorkerSchema.TcLifecycleStatus} übersprungen)");
        }
    }

    static void AddString(JObject tc, string packKey, string column, IDictionary<string, object> fields)
    {
        var v = tc.Value<string>(packKey);
        if (!string.IsNullOrWhiteSpace(v)) fields[column] = v!.Trim();
    }

    static void AddInt(JObject tc, string packKey, string column, IDictionary<string, object> fields, Action<string>? log)
    {
        var v = tc.Value<string>(packKey);
        if (string.IsNullOrWhiteSpace(v)) return;
        if (int.TryParse(v!.Trim(), out var n)) fields[column] = n;
        else log?.Invoke($"  ({packKey}='{v}' nicht numerisch - {column} übersprungen)");
    }

    /// <summary>
    /// Maps a front-matter lifecycle status keyword to the global jbe_lifecyclestatus OptionSet value,
    /// or null when unknown. Thin delegate to <see cref="WorkerSchema.LifecycleValueFromKeyword"/>
    /// (the SSOT shared with export-defs); public for unit testing the keyword map.
    /// </summary>
    public static int? MapLifecycle(string statusKeyword) => WorkerSchema.LifecycleValueFromKeyword(statusKeyword);

    static Guid? FindTestCaseId(IOrganizationService service, ITestCenterConfig cfg, string testId)
    {
        var q = new QueryExpression(cfg.TestCaseEntity)
        {
            ColumnSet = new ColumnSet(false),
            Criteria = new FilterExpression
            {
                Conditions = { new ConditionExpression("jbe_testid", ConditionOperator.Equal, testId) }
            },
            TopCount = 1
        };
        return service.RetrieveMultiple(q).Entities.FirstOrDefault()?.Id;
    }
}
