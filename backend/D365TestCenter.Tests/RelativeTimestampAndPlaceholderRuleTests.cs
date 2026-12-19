using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using D365TestCenter.Core;
using D365TestCenter.Core.Validation;
using Xunit;

namespace D365TestCenter.Tests;

/// <summary>
/// ADR-2026-12-02-1903: general relative time stamp placeholder
/// ({TIMESTAMP_MINUS_&lt;n&gt;&lt;M|H|D&gt;}, {TIMESTAMP_PLUS_...}) and the pack validator rule
/// PLACEHOLDER_UNKNOWN that asks the engine which tokens it resolves.
/// </summary>
public class RelativeTimestampAndPlaceholderRuleTests
{
    private const string Format = "yyyyMMdd_HHmmss_fff";
    private readonly PlaceholderEngine _engine = new();

    private static TestContext Ctx() => new() { TestId = "TC-REL" };

    /// <summary>Resolves the token and returns the offset to 'now' (resolve time).</summary>
    private TimeSpan ResolveOffset(string token)
    {
        var before = DateTime.UtcNow;
        var resolved = _engine.Resolve(token, Ctx());
        var after = DateTime.UtcNow;
        Assert.True(DateTime.TryParseExact(resolved, Format, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value),
            $"'{token}' resolved to '{resolved}', not a {Format} time stamp");
        // The engine anchors on a 'now' between before and after; the format keeps milliseconds.
        var mid = before + TimeSpan.FromTicks((after - before).Ticks / 2);
        return value - mid;
    }

    private static void AssertAbout(TimeSpan expected, TimeSpan actual) =>
        Assert.True(Math.Abs((actual - expected).TotalSeconds) < 60,
            $"expected about {expected}, got {actual}");

    [Fact]
    public void MinusThreeDays_ResolvesToThreeDaysAgo()
    {
        AssertAbout(TimeSpan.FromDays(-3), ResolveOffset("{TIMESTAMP_MINUS_3D}"));
    }

    [Theory]
    [InlineData("{TIMESTAMP_MINUS_45M}", -45 * 60)]
    [InlineData("{TIMESTAMP_MINUS_12H}", -12 * 3600)]
    [InlineData("{TIMESTAMP_PLUS_7D}", 7 * 86400)]
    [InlineData("{TIMESTAMP_PLUS_90M}", 90 * 60)]
    [InlineData("{TIMESTAMP_MINUS_9999D}", -9999 * 86400)]
    public void GeneralForm_ResolvesEachUnitAndDirection(string token, int expectedSeconds)
    {
        AssertAbout(TimeSpan.FromSeconds(expectedSeconds), ResolveOffset(token));
    }

    [Theory]
    [InlineData("{TIMESTAMP_MINUS_30M}", -30 * 60)]
    [InlineData("{TIMESTAMP_MINUS_1H}", -3600)]
    [InlineData("{TIMESTAMP_MINUS_2H}", -2 * 3600)]
    [InlineData("{TIMESTAMP_MINUS_3H}", -3 * 3600)]
    [InlineData("{TIMESTAMP_MINUS_1D}", -86400)]
    [InlineData("{TIMESTAMP_PLUS_1H}", 3600)]
    [InlineData("{TIMESTAMP_PLUS_2H}", 2 * 3600)]
    [InlineData("{TIMESTAMP_PLUS_1D}", 86400)]
    public void FormerFixedNames_KeepTheirOffset(string token, int expectedSeconds)
    {
        AssertAbout(TimeSpan.FromSeconds(expectedSeconds), ResolveOffset(token));
    }

    [Fact]
    public void SeveralOffsetsInOneString_ShareTheSameNow()
    {
        var resolved = _engine.Resolve("{TIMESTAMP_MINUS_1D}|{TIMESTAMP_MINUS_24H}|{TIMESTAMP_MINUS_1440M}", Ctx());
        var parts = resolved.Split('|');
        Assert.Equal(3, parts.Length);
        Assert.Equal(parts[0], parts[1]);
        Assert.Equal(parts[0], parts[2]);
    }

    [Theory]
    [InlineData("{TIMESTAMP_MINUS_3X}")]
    [InlineData("{TIMESTAMP_MINUS_12345D}")]
    [InlineData("{TIMESTAMP_MINUS_D}")]
    [InlineData("{TIMESTAMP_MINUS_3d}")]
    public void MalformedOffsets_StayLiteral(string token)
    {
        Assert.Equal(token, _engine.Resolve(token, Ctx()));
    }

    // ── IsKnownPlaceholder ────────────────────────────────────────────

    [Theory]
    [InlineData("{TESTID}")]
    [InlineData("{PREFIX}")]
    [InlineData("{TIMESTAMP}")]
    [InlineData("{TIMESTAMP_COMPACT}")]
    [InlineData("{TIMESTAMP_ISO}")]
    [InlineData("{GUID}")]
    [InlineData("{NOW_UTC}")]
    [InlineData("{NOW_MINUS_1H}")]
    [InlineData("{CONTACT_ID}")]
    [InlineData("{ACCOUNT_ID}")]
    [InlineData("{TIMESTAMP_MINUS_3D}")]
    [InlineData("{TIMESTAMP_PLUS_15M}")]
    [InlineData("{GENERATED:email}")]
    [InlineData("{RECORD:acc}")]
    [InlineData("{RESULT:acc.name}")]
    [InlineData("{ROW:city}")]
    [InlineData("{acc.id}")]
    [InlineData("{acc.fields.name}")]
    [InlineData("{res.outputs.Id}")]
    [InlineData("{res.outputs.Targets[type=contact]}")]
    public void IsKnownPlaceholder_AcceptsEveryResolvableShape(string token)
    {
        Assert.True(PlaceholderEngine.IsKnownPlaceholder(token), token);
    }

    [Theory]
    [InlineData("{TIMESTAMP_MINUS_3Q}")]
    [InlineData("{TIMESTAMP_MINUS_12345D}")]
    [InlineData("{CURRENT_USER}")]
    [InlineData("{task1.regardingobjectid}")]
    [InlineData("{testid}")]
    [InlineData("{RECORD:acc}x")]
    [InlineData("TESTID")]
    [InlineData("")]
    public void IsKnownPlaceholder_RejectsUnknownOrMalformed(string token)
    {
        Assert.False(PlaceholderEngine.IsKnownPlaceholder(token), token);
    }

    /// <summary>
    /// Drift guard: every static name the engine declares really resolves, so the
    /// validator never accepts a name that would stay a literal. {CONTACT_ID} and
    /// {ACCOUNT_ID} need a registered record and are excluded here; {ORG_URL} and
    /// {CURRENT_USER_ID} get the connection values the runner sets.
    /// </summary>
    [Fact]
    public void EveryStaticName_IsReplacedByResolve()
    {
        foreach (var name in PlaceholderEngine.StaticPlaceholderNames.Where(n => n is not ("CONTACT_ID" or "ACCOUNT_ID")))
        {
            var token = "{" + name + "}";
            var ctx = Ctx();
            ctx.OrganizationUrl = "https://contoso.crm4.dynamics.com";
            ctx.CurrentUserIdProvider = () => Guid.NewGuid();
            Assert.DoesNotContain(token, _engine.Resolve(token, ctx));
        }
    }

    // ── PLACEHOLDER_UNKNOWN ──────────────────────────────────────────

    private static TestCase Tc(params TestStep[] steps) => new()
    {
        Id = "TC-PH-01",
        Title = "placeholder rule test",
        Enabled = true,
        Steps = new List<TestStep>(steps)
    };

    private static TestStep Create(int n, string alias, Dictionary<string, object?> fields) => new()
    {
        StepNumber = n, Action = "CreateRecord", Entity = "contacts", Alias = alias, Fields = fields
    };

    [Fact]
    public void UnknownPlaceholder_IsReportedAsWarning()
    {
        var tc = Tc(Create(1, "c1", new Dictionary<string, object?>
        {
            ["lastname"] = "x",
            ["contoso_lastsourcechange"] = "{TIMESTAMP_MINUS_3Q}"
        }));
        var findings = new PackValidator().ValidateOne(tc).Findings.Where(f => f.Code == "PLACEHOLDER_UNKNOWN").ToList();
        var finding = Assert.Single(findings);
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Equal(1, finding.StepNumber);
        Assert.Contains("{TIMESTAMP_MINUS_3Q}", finding.Message);
    }

    [Fact]
    public void SameUnknownTokenTwiceInOneStep_IsReportedOnce_AndAgainInAnotherStep()
    {
        var tc = Tc(
            Create(1, "c1", new Dictionary<string, object?> { ["a"] = "{CURRENT_USER}", ["b"] = "{CURRENT_USER}" }),
            Create(2, "c2", new Dictionary<string, object?> { ["a"] = "{CURRENT_USER}" }));
        var findings = new PackValidator().ValidateOne(tc).Findings.Where(f => f.Code == "PLACEHOLDER_UNKNOWN").ToList();
        Assert.Equal(2, findings.Count);
        Assert.Equal(new int?[] { 1, 2 }, findings.Select(f => f.StepNumber).ToArray());
    }

    [Fact]
    public void KnownPlaceholdersAndNonPlaceholderBraces_AreNotReported()
    {
        var tc = Tc(
            Create(1, "c1", new Dictionary<string, object?>
            {
                ["d3"] = "{TIMESTAMP_MINUS_3D}",
                ["d1"] = "{TIMESTAMP_MINUS_1D}",
                ["mail"] = "{GENERATED:email}",
                ["name"] = "ITT {TESTID} {PREFIX} {GUID} {TIMESTAMP} {NOW_UTC} {CONTACT_ID}",
                ["row"] = "{ROW:city}",
                ["json"] = "{\"a\":1}",
                ["fmt"] = "{0} and {1}",
                ["guid"] = "{6f9619ff-8b86-d011-b42d-00c04fc964ff}",
                ["empty"] = "{}"
            }),
            new TestStep
            {
                StepNumber = 2, Action = "UpdateRecord", Entity = "contacts", RecordRef = "{c1.id}",
                Fields = new Dictionary<string, object?>
                {
                    ["parentcustomerid_contact@odata.bind"] = "/contacts({RECORD:c1})",
                    ["description"] = "{c1.fields.lastname} {RESULT:c1.lastname}"
                }
            },
            new TestStep
            {
                StepNumber = 3, Action = "ExecuteRequest", RequestName = "x", OutputAlias = "res",
                Fields = new Dictionary<string, object?> { ["Target"] = "{c1.id}" }
            },
            new TestStep
            {
                StepNumber = 4, Action = "Assert", Target = "Record", RecordRef = "{res.outputs.Targets[type=contact]}",
                Field = "lastname", Operator = "Equals", Value = "{res.outputs.Name}"
            });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "PLACEHOLDER_UNKNOWN");
    }

    // ── Korrekturen nach der Codex-Zweitprüfung (Lauf 1) ───────────────

    /// <summary>Exact offset against {TIMESTAMP} from the same Resolve call (same 'now').</summary>
    [Theory]
    [InlineData("{TIMESTAMP_MINUS_3D}", -3 * 86400)]
    [InlineData("{TIMESTAMP_MINUS_30M}", -30 * 60)]
    [InlineData("{TIMESTAMP_PLUS_2H}", 2 * 3600)]
    [InlineData("{TIMESTAMP_PLUS_0D}", 0)]
    public void Offset_IsExactAgainstTimestampOfSameCall(string token, int expectedSeconds)
    {
        var parts = _engine.Resolve("{TIMESTAMP}|" + token, Ctx()).Split('|');
        var baseValue = DateTime.ParseExact(parts[0], Format, CultureInfo.InvariantCulture);
        var value = DateTime.ParseExact(parts[1], Format, CultureInfo.InvariantCulture);
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), value - baseValue);
    }

    /// <summary>
    /// Codex blockers run 1 and 2: under a non-Gregorian caller culture (th-TH) the whole
    /// TIMESTAMP family stays Gregorian, because TestRunner reads the digits back as a
    /// Gregorian date for DateTime fields. {TIMESTAMP_MINUS_3D} must mean three days ago.
    /// </summary>
    [Fact]
    public void ThaiCulture_TimestampFamilyStaysGregorian()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("th-TH");
            var before = DateTime.UtcNow;
            var parts = _engine.Resolve("{TIMESTAMP}|{TIMESTAMP_PLUS_0D}|{TIMESTAMP_MINUS_3D}|{TIMESTAMP_COMPACT}", Ctx()).Split('|');
            Assert.Equal(parts[0], parts[1]);
            var stamp = DateTime.ParseExact(parts[0], Format, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            Assert.True(Math.Abs((stamp - before).TotalSeconds) < 60, $"{parts[0]} is not now ({before:O})");
            var minus3 = DateTime.ParseExact(parts[2], Format, CultureInfo.InvariantCulture);
            Assert.Equal(TimeSpan.FromDays(-3), minus3 - DateTime.ParseExact(parts[0], Format, CultureInfo.InvariantCulture));
            Assert.StartsWith(parts[0].Substring(0, 8), parts[3]);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void NonAsciiDigit_IsNeitherKnownNorResolved()
    {
        const string token = "{TIMESTAMP_PLUS_٣D}";
        Assert.False(PlaceholderEngine.IsKnownPlaceholder(token));
        Assert.Equal(token, _engine.Resolve(token, Ctx()));
    }

    [Theory]
    [InlineData("{x {TESTID}}")]
    [InlineData("{{TESTID}}")]
    public void IsKnownPlaceholder_RequiresTheWholeToken(string token)
    {
        Assert.False(PlaceholderEngine.IsKnownPlaceholder(token));
    }

    private static List<ValidationFinding> Unknown(TestCase tc) =>
        new PackValidator().ValidateOne(tc).Findings.Where(f => f.Code == "PLACEHOLDER_UNKNOWN").ToList();

    /// <summary>Codex blocker 2: two unnumbered steps each get their own finding.</summary>
    [Fact]
    public void TwoUnnumberedSteps_EachGetAFinding()
    {
        var tc = Tc(
            Create(0, "c1", new Dictionary<string, object?> { ["lastname"] = "{CURRENT_USER}" }),
            Create(0, "c2", new Dictionary<string, object?> { ["lastname"] = "{CURRENT_USER}" }));
        var findings = Unknown(tc);
        Assert.Equal(2, findings.Count);
        Assert.Contains("step 1 in list order", findings[0].Message);
        Assert.Contains("step 2 in list order", findings[1].Message);
    }

    [Theory]
    [InlineData("{GENERATED:}")]
    [InlineData("{ROW:}")]
    [InlineData("{TIMESTAMP_MINUS_-1D}")]
    [InlineData("{TIMESTAMP_MINUS_3 D}")]
    [InlineData("{TIMESTAMP_PLUS_٣D}")]
    public void EmptyArgumentsAndTimestampTypos_AreReported(string token)
    {
        var tc = Tc(Create(1, "c1", new Dictionary<string, object?> { ["lastname"] = token }));
        var finding = Assert.Single(Unknown(tc));
        Assert.Contains(token, finding.Message);
    }

    [Fact]
    public void NonResolutionSites_AreNotScanned()
    {
        var evaluate = new TestStep
        {
            StepNumber = 1, Action = "BrowserAction", Expression = "() => { const name = 'abc'; return {name}; }"
        };
        var expectEx = Create(2, "c1", new Dictionary<string, object?> { ["lastname"] = "x" });
        expectEx.ExpectException = new ExpectExceptionSpec { MessageMatches = @"\p{L}+" };
        var commented = new TestStep { StepNumber = 3, Action = "Wait", WaitSeconds = 1 };
        commented.AdditionalData = new Dictionary<string, Newtonsoft.Json.Linq.JToken>
        {
            ["comment"] = "Example: {CURRENT_USER}"
        };
        Assert.Empty(Unknown(Tc(evaluate, expectEx, commented)));
    }

    [Fact]
    public void LowercaseRecordPrefix_IsAcceptedInRecordRefOnly()
    {
        var update = new TestStep
        {
            StepNumber = 2, Action = "UpdateRecord", Entity = "contacts", RecordRef = "{record:c1}",
            Fields = new Dictionary<string, object?> { ["description"] = "{record:c1}" }
        };
        var findings = Unknown(Tc(Create(1, "c1", new Dictionary<string, object?> { ["lastname"] = "x" }), update));
        var finding = Assert.Single(findings);
        Assert.Equal(2, finding.StepNumber);
    }

    /// <summary>Codex blocker run 2: exclusions are bound to model paths, not to names in payload.</summary>
    [Theory]
    [InlineData("note")]
    [InlineData("comment")]
    [InlineData("expression")]
    [InlineData("messageMatches")]
    public void PayloadFieldsNamedLikeExcludedKeys_AreStillChecked(string fieldName)
    {
        var tc = Tc(Create(1, "c1", new Dictionary<string, object?> { [fieldName] = "{CURRENT_USER}" }));
        Assert.Single(Unknown(tc));
    }

    [Fact]
    public void ExpectExceptionMessageContains_IsStillChecked()
    {
        var step = Create(1, "c1", new Dictionary<string, object?> { ["lastname"] = "x" });
        step.ExpectException = new ExpectExceptionSpec { MessageContains = "{CURRENT_USER}" };
        Assert.Single(Unknown(Tc(step)));
    }

    /// <summary>Codex blocker run 2: the case-insensitive RECORD exception holds only for step-level recordRef/alias.</summary>
    [Fact]
    public void RequestParameterNamedRecordRef_GetsNoRecordException()
    {
        var exec = new TestStep
        {
            StepNumber = 2, Action = "ExecuteRequest", RequestName = "x",
            Fields = new Dictionary<string, object?> { ["recordRef"] = "{record:c1}" }
        };
        var finding = Assert.Single(Unknown(Tc(Create(1, "c1", new Dictionary<string, object?> { ["lastname"] = "x" }), exec)));
        Assert.Equal(2, finding.StepNumber);
    }

    /// <summary>Codex follow-up question: the alias exception holds only where the runner unwraps it.</summary>
    [Fact]
    public void LowercaseRecordInAlias_IsAcceptedOnlyForUpdateRecordWithoutRecordRef()
    {
        var create = Create(1, "c1", new Dictionary<string, object?> { ["lastname"] = "x" });
        var update = new TestStep
        {
            StepNumber = 2, Action = "UpdateRecord", Entity = "contacts", Alias = "{record:c1}",
            Fields = new Dictionary<string, object?> { ["lastname"] = "y" }
        };
        Assert.Empty(Unknown(Tc(create, update)));

        var wait = new TestStep { StepNumber = 2, Action = "WaitForAsyncCompletion", Alias = "{record:c1}" };
        Assert.Single(Unknown(Tc(create, wait)));

        var embedded = new TestStep
        {
            StepNumber = 2, Action = "UpdateRecord", Entity = "contacts", RecordRef = "x{record:c1}",
            Fields = new Dictionary<string, object?> { ["lastname"] = "y" }
        };
        Assert.Single(Unknown(Tc(create, embedded)));
    }

    /// <summary>Codex follow-up 2: mirror exactly the four runner actions that unwrap the prefix.</summary>
    [Theory]
    [InlineData("UpdateRecord", null, "{record:c1}", 0)]
    [InlineData("DeleteRecord", null, "{record:c1}", 0)]
    [InlineData("WaitForFieldValue", null, "{record:c1}", 0)]
    [InlineData("RetrieveRecord", null, "{record:c1}", 0)]
    [InlineData("RetrieveRecord", "{record:c1}", null, 0)]
    [InlineData("UpdateRecord", "{record:c1}", null, 0)]
    [InlineData("UpdateRecord", "", "{record:c1}", 1)]
    [InlineData("RetrieveRecord", "{record:c1}", "", 1)]
    [InlineData("WaitForAsyncCompletion", null, "{record:c1}", 1)]
    [InlineData("Assert", "{record:c1}", null, 1)]
    public void LowercaseRecordPrefix_FollowsTheRunnerReferencePick(string action, string? recordRef, string? alias, int expected)
    {
        var create = Create(1, "c1", new Dictionary<string, object?> { ["lastname"] = "x" });
        var step = new TestStep { StepNumber = 2, Action = action, RecordRef = recordRef, Alias = alias };
        Assert.Equal(expected, Unknown(Tc(create, step)).Count);
    }

    /// <summary>Codex follow-up 3: Assert with target Record unwraps recordRef (AssertionEngine).</summary>
    [Theory]
    [InlineData("Record", 0)]
    [InlineData("record", 0)]
    [InlineData("Query", 1)]
    public void LowercaseRecordPrefix_InAssertRecordRef_FollowsTheTarget(string target, int expected)
    {
        var create = Create(1, "c1", new Dictionary<string, object?> { ["lastname"] = "x" });
        var assert = new TestStep
        {
            StepNumber = 2, Action = "Assert", Target = target, RecordRef = "{record:c1}",
            Field = "lastname", Operator = "Equals", Value = "x"
        };
        Assert.Equal(expected, Unknown(Tc(create, assert)).Count);
    }
}
