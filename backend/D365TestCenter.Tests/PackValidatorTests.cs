using System.Collections.Generic;
using System.Linq;
using D365TestCenter.Core;
using D365TestCenter.Core.Validation;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using Xunit;

namespace D365TestCenter.Tests;

/// <summary>
/// Tests for OE-6 Phase 1 pack validator. Each rule has at least one positive
/// (rule fires) and one negative (rule stays silent) coverage. Plus three
/// integration tests against TestRunner that prove the engine aborts the test
/// with Outcome=Error when the validator reports an Error finding.
/// </summary>
public class PackValidatorTests
{
    // ════════════════════════════════════════════════════════════════
    //  ACTION_UNKNOWN
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void ActionUnknown_Typo_FlagsWithSuggestion()
    {
        var tc = TestCaseWith(new TestStep { StepNumber = 1, Action = "CreateRecrd" });
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "ACTION_UNKNOWN");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.Contains("CreateRecord", finding.Suggestion);
    }

    [Fact]
    public void ActionUnknown_FarOff_NoSuggestion()
    {
        var tc = TestCaseWith(new TestStep { StepNumber = 1, Action = "ZebraStripes" });
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "ACTION_UNKNOWN");
        Assert.DoesNotContain("Did you mean", finding.Suggestion ?? "");
    }

    [Fact]
    public void ActionEmpty_IsError()
    {
        var tc = TestCaseWith(new TestStep { StepNumber = 1, Action = "" });
        var report = new PackValidator().ValidateOne(tc);

        AssertSingle(report, "ACTION_UNKNOWN");
    }

    [Fact]
    public void KnownActions_DoNotFlag()
    {
        foreach (var action in PackValidator.KnownActions)
        {
            var step = new TestStep
            {
                StepNumber = 1,
                Action = action,
                Entity = "accounts",
                RequestName = "Stub", // satisfy R4
                Fields = new Dictionary<string, object?>(),
                RecordRef = "{a.id}", // satisfy R7 Record
                Filter = new List<FilterCondition> { new FilterCondition { Field = "name", Operator = "eq", Value = "x" } },
                Target = "Query"
            };
            var tc = TestCaseWith(step);
            var report = new PackValidator().ValidateOne(tc);
            Assert.DoesNotContain(report.Findings, f => f.Code == "ACTION_UNKNOWN");
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  TRACKRECORD_MISSING_FIELDS (FB-54)
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void TrackRecord_MissingRecordId_IsError()
    {
        var tc = TestCaseWith(new TestStep { StepNumber = 1, Action = "TrackRecord", Entity = "invoices" });
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "TRACKRECORD_MISSING_FIELDS");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void TrackRecord_Complete_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "TrackRecord", Entity = "invoices",
            Alias = "inv", RecordId = "{result.outputs.InvoiceId}"
        });
        var report = new PackValidator().ValidateOne(tc);

        Assert.DoesNotContain(report.Findings, f => f.Code == "TRACKRECORD_MISSING_FIELDS");
        Assert.DoesNotContain(report.Findings, f => f.Code == "ACTION_UNKNOWN");
    }

    // ════════════════════════════════════════════════════════════════
    //  FILTER_FIELD_NOT_LOGICAL
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void FilterField_ODataFormat_IsError()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "WaitForRecord",
            Entity = "contacts",
            Filter = new List<FilterCondition>
            {
                new FilterCondition { Field = "_contoso_contactid_value", Operator = "eq", Value = "{c.id}" }
            }
        });
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "FILTER_FIELD_NOT_LOGICAL");
        Assert.Contains("contoso_contactid", finding.Suggestion);
    }

    [Fact]
    public void FilterField_LogicalName_Ok()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "WaitForRecord",
            Entity = "contacts",
            Filter = new List<FilterCondition>
            {
                new FilterCondition { Field = "contoso_contactid", Operator = "eq", Value = "{c.id}" }
            }
        });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "FILTER_FIELD_NOT_LOGICAL");
    }

    // ════════════════════════════════════════════════════════════════
    //  FILTER_OPERATOR_VALUE_NULL
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void FilterOperator_EqValueNull_SuggestsIsnull()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "WaitForRecord",
            Entity = "contacts",
            Filter = new List<FilterCondition>
            {
                new FilterCondition { Field = "applicationid", Operator = "eq", Value = null }
            }
        });
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "FILTER_OPERATOR_VALUE_NULL");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.Contains("isnull", finding.Suggestion);
    }

    [Fact]
    public void FilterOperator_NeValueNull_SuggestsIsnotnull()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "WaitForRecord",
            Entity = "contacts",
            Filter = new List<FilterCondition>
            {
                new FilterCondition { Field = "applicationid", Operator = "ne", Value = null }
            }
        });
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "FILTER_OPERATOR_VALUE_NULL");
        Assert.Contains("isnotnull", finding.Suggestion);
    }

    [Fact]
    public void FilterOperator_IsNull_Ok()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "WaitForRecord",
            Entity = "contacts",
            Filter = new List<FilterCondition>
            {
                new FilterCondition { Field = "applicationid", Operator = "isnull" }
            }
        });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "FILTER_OPERATOR_VALUE_NULL");
    }

    // ════════════════════════════════════════════════════════════════
    //  EXECUTEREQUEST_MISSING_NAME
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void ExecuteRequest_AllNameSourcesEmpty_IsError()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "ExecuteRequest",
            Fields = new Dictionary<string, object?> { ["LeadId"] = "x" }
        });
        var report = new PackValidator().ValidateOne(tc);

        AssertSingle(report, "EXECUTEREQUEST_MISSING_NAME");
    }

    [Fact]
    public void ExecuteRequest_EntityFallback_Ok()
    {
        // ADR-0007: 'entity' is part of the fallback chain for the request name
        // (legacy CallCustomApi packs). Must NOT be flagged.
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "CallCustomApi",
            Entity = "contoso_CancelInvoice",
            Fields = new Dictionary<string, object?> { ["InvoiceId"] = "x" }
        });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "EXECUTEREQUEST_MISSING_NAME");
    }

    [Fact]
    public void ExecuteAction_OnlyApiName_Ok()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "ExecuteAction",
            ApiName = "contoso_CancelInvoice",
            Parameters = new Dictionary<string, object?> { ["InvoiceId"] = "x" }
        });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "EXECUTEREQUEST_MISSING_NAME");
    }

    // ════════════════════════════════════════════════════════════════
    //  LOOKUP_BIND_FORMAT
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void LookupBind_ODataFormat_IsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "CreateRecord",
            Entity = "contacts",
            Fields = new Dictionary<string, object?>
            {
                ["_parentcustomerid_value@odata.bind"] = "/accounts({a.id})"
            }
        });
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "LOOKUP_BIND_FORMAT");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Contains("parentcustomerid@odata.bind", finding.Suggestion);
    }

    [Fact]
    public void LookupBind_LogicalName_Ok()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "CreateRecord",
            Entity = "contacts",
            Fields = new Dictionary<string, object?>
            {
                ["parentcustomerid_account@odata.bind"] = "/accounts({a.id})"
            }
        });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "LOOKUP_BIND_FORMAT");
    }

    // ════════════════════════════════════════════════════════════════
    //  STATECODE_STATUSCODE_HINT
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void Statuscode_WithoutStatecode_IsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "UpdateRecord",
            Alias = "task1",
            Fields = new Dictionary<string, object?> { ["statuscode"] = 5 }
        });
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "STATECODE_STATUSCODE_HINT");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
    }

    [Fact]
    public void Statuscode_WithStatecode_Ok()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "UpdateRecord",
            Alias = "task1",
            Fields = new Dictionary<string, object?>
            {
                ["statuscode"] = 5,
                ["statecode"] = 1
            }
        });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "STATECODE_STATUSCODE_HINT");
    }

    // ════════════════════════════════════════════════════════════════
    //  ASSERT_TARGET_INCOMPLETE
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void Assert_TargetQueryWithoutEntity_IsError()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "Assert",
            Target = "Query",
            Field = "name",
            Operator = "Equals",
            Value = "X"
        });
        var report = new PackValidator().ValidateOne(tc);
        AssertSingle(report, "ASSERT_TARGET_INCOMPLETE");
    }

    [Fact]
    public void Assert_TargetRecordWithoutRecordRef_IsError()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "Assert",
            Target = "Record",
            Field = "name",
            Operator = "Equals",
            Value = "X"
        });
        var report = new PackValidator().ValidateOne(tc);
        AssertSingle(report, "ASSERT_TARGET_INCOMPLETE");
    }

    [Fact]
    public void Assert_TargetQueryComplete_Ok()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "Assert",
            Target = "Query",
            Entity = "accounts",
            Filter = new List<FilterCondition>
            {
                new FilterCondition { Field = "name", Operator = "eq", Value = "X" }
            },
            Field = "websiteurl",
            Operator = "IsNotNull"
        });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "ASSERT_TARGET_INCOMPLETE");
    }

    // ════════════════════════════════════════════════════════════════
    //  STEP_NUMBER_DUPLICATE
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void StepNumberDuplicate_IsWarning()
    {
        var tc = new TestCase
        {
            Id = "TC-DUP-01",
            Title = "duplicate step numbers",
            Steps = new List<TestStep>
            {
                new TestStep { StepNumber = 1, Action = "Wait", WaitSeconds = 1 },
                new TestStep { StepNumber = 1, Action = "Wait", WaitSeconds = 1 }
            }
        };
        var report = new PackValidator().ValidateOne(tc);
        AssertSingle(report, "STEP_NUMBER_DUPLICATE");
    }

    // ════════════════════════════════════════════════════════════════
    //  Multiple findings + canonical pack
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void CanonicalPack_NoFindings()
    {
        var tc = new TestCase
        {
            Id = "CANON-01",
            Title = "canonical",
            Steps = new List<TestStep>
            {
                new TestStep
                {
                    StepNumber = 1, Action = "CreateRecord", Entity = "accounts", Alias = "a",
                    Fields = new Dictionary<string, object?> { ["name"] = "Demo" }
                },
                new TestStep
                {
                    StepNumber = 2, Action = "Assert", Target = "Record",
                    RecordRef = "{a.id}", Field = "name", Operator = "Equals", Value = "Demo"
                }
            }
        };
        var report = new PackValidator().ValidateOne(tc);
        Assert.Empty(report.Findings);
        Assert.False(report.HasErrors);
    }

    [Fact]
    public void MultipleTests_FindingsCarryTestId()
    {
        var a = TestCaseWith(new TestStep { StepNumber = 1, Action = "WrongAction" });
        a.Id = "AAA";
        var b = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "WaitForRecord", Entity = "x",
            Filter = new List<FilterCondition> { new FilterCondition { Field = "_x_value", Operator = "eq", Value = "v" } }
        });
        b.Id = "BBB";

        var report = new PackValidator().Validate(new[] { a, b });

        Assert.Equal(2, report.ErrorCount);
        Assert.Contains(report.Findings, f => f.TestId == "AAA" && f.Code == "ACTION_UNKNOWN");
        Assert.Contains(report.Findings, f => f.TestId == "BBB" && f.Code == "FILTER_FIELD_NOT_LOGICAL");
    }

    // ════════════════════════════════════════════════════════════════
    //  R10 PRECONDITIONS_OBSOLETE / ASSERTIONS_OBSOLETE (Bridge T6)
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void ObsoleteAssertionsArray_FromJson_IsError()
    {
        // Top-level assertions[] is the pre-ADR-0004 schema. Newtonsoft drops it
        // (TestCase only has Steps); [JsonExtensionData] keeps it visible to R10.
        const string json = """
        {
            "id": "OBS-ASSERT-01", "title": "obsolete top-level assertions",
            "steps": [
                { "stepNumber": 1, "action": "CreateRecord", "entity": "accounts", "fields": { "name": "x" } }
            ],
            "assertions": [
                { "field": "name", "operator": "Equals", "value": "x" }
            ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "ASSERTIONS_OBSOLETE");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.Null(finding.StepNumber);
        Assert.Contains("assertions", finding.Message);
    }

    [Fact]
    public void ObsoletePreconditionsArray_FromJson_IsError()
    {
        const string json = """
        {
            "id": "OBS-PRE-01", "title": "obsolete top-level preconditions",
            "preconditions": [
                { "action": "CreateRecord", "entity": "accounts" }
            ],
            "steps": [
                { "stepNumber": 1, "action": "Assert", "target": "Record", "recordRef": "{a.id}", "field": "name", "operator": "Equals", "value": "x" }
            ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "PRECONDITIONS_OBSOLETE");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void BothObsoleteArrays_FromJson_TwoErrors()
    {
        const string json = """
        {
            "id": "OBS-BOTH-01", "title": "both obsolete arrays",
            "preconditions": [ { "action": "CreateRecord" } ],
            "assertions": [ { "field": "x", "operator": "Equals", "value": "y" } ],
            "steps": [ { "stepNumber": 1, "action": "Wait", "waitSeconds": 1 } ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        Assert.Contains(report.Findings, f => f.Code == "PRECONDITIONS_OBSOLETE");
        Assert.Contains(report.Findings, f => f.Code == "ASSERTIONS_OBSOLETE");
    }

    [Fact]
    public void ModernStepsOnly_FromJson_NoObsoleteFinding()
    {
        const string json = """
        {
            "id": "MOD-01", "title": "modern steps-only",
            "steps": [
                { "stepNumber": 1, "action": "CreateRecord", "entity": "accounts", "fields": { "name": "x" } }
            ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        Assert.DoesNotContain(report.Findings, f => f.Code == "ASSERTIONS_OBSOLETE" || f.Code == "PRECONDITIONS_OBSOLETE");
    }

    [Fact]
    public void ObsoleteRule_DirectlyConstructedTestCase_NullSafe()
    {
        // A TestCase built in code (not deserialized) has AdditionalData=null.
        // The rule must not throw.
        var tc = new TestCase { Id = "X", Title = "code-built", Steps = new List<TestStep>() };
        var report = new PackValidator().ValidateOne(tc);

        Assert.DoesNotContain(report.Findings, f => f.Code == "ASSERTIONS_OBSOLETE" || f.Code == "PRECONDITIONS_OBSOLETE");
    }

    // ════════════════════════════════════════════════════════════════
    //  STEP_KEY_UNKNOWN (Backlog N)
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void UnknownStepKey_WithinSeconds_FromJson_IsWarning()
    {
        // FB-45: 'withinSeconds' is not a step key; the DateSetRecently tolerance
        // belongs in 'value'. Newtonsoft drops it; [JsonExtensionData] on TestStep
        // keeps it visible so STEP_KEY_UNKNOWN can warn.
        const string json = """
        {
            "id": "UK-WS-01", "title": "unknown step key withinSeconds",
            "steps": [
                { "stepNumber": 1, "action": "Assert", "target": "Record", "recordRef": "{a.id}",
                  "field": "modifiedon", "operator": "DateSetRecently", "withinSeconds": 160 }
            ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "STEP_KEY_UNKNOWN");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Equal(1, finding.StepNumber);
        Assert.Contains("withinSeconds", finding.Message);
    }

    [Fact]
    public void UnknownStepKey_CloseTypo_SuggestsKnownKey()
    {
        // 'timeoutSecond' is Levenshtein distance 1 from 'timeoutSeconds'.
        const string json = """
        {
            "id": "UK-TYPO-01", "title": "close typo",
            "steps": [
                { "stepNumber": 1, "action": "WaitForNotExists", "entity": "contacts", "timeoutSecond": 90 }
            ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "STEP_KEY_UNKNOWN");
        Assert.Contains("timeoutSeconds", finding.Suggestion);
    }

    [Fact]
    public void UnknownStepKey_TimeoutMs_RealWorld_IsWarning()
    {
        // Empirical Backlog-N finding: BrowserAction waitFor with 'timeoutMs' instead
        // of 'timeoutSeconds'. Wrong concept (far from any key), so generic hint.
        const string json = """
        {
            "id": "UK-TMS-01", "title": "timeoutMs typo",
            "steps": [
                { "stepNumber": 1, "action": "BrowserAction", "operation": "waitFor", "selector": "[role='row']", "timeoutMs": 30000 }
            ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        var finding = AssertSingle(report, "STEP_KEY_UNKNOWN");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Contains("timeoutMs", finding.Message);
    }

    [Fact]
    public void KnownStepKeysOnly_FromJson_NoUnknownKeyFinding()
    {
        // All keys are part of the TestStep schema -> no STEP_KEY_UNKNOWN.
        const string json = """
        {
            "id": "UK-OK-01", "title": "all known keys",
            "steps": [
                { "stepNumber": 1, "action": "WaitForNotExists", "entity": "contacts",
                  "filter": [ { "field": "contactid", "operator": "eq", "value": "{c.id}" } ],
                  "timeoutSeconds": 90, "pollingIntervalMs": 2000, "maxDurationMs": 60000, "description": "wait" }
            ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        Assert.DoesNotContain(report.Findings, f => f.Code == "STEP_KEY_UNKNOWN");
    }

    [Fact]
    public void UnknownStepKey_CommentAnnotation_NotFlagged()
    {
        // 'comment' is an intentional inline-documentation key (allow-listed),
        // empirically used in project UI packs. Must not be flagged.
        const string json = """
        {
            "id": "UK-CMT-01", "title": "comment annotation",
            "steps": [
                { "stepNumber": 1, "action": "Wait", "waitSeconds": 1, "comment": "inline note" }
            ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;
        var report = new PackValidator().ValidateOne(tc);

        Assert.DoesNotContain(report.Findings, f => f.Code == "STEP_KEY_UNKNOWN");
    }

    [Fact]
    public void UnknownStepKey_DirectlyConstructedStep_NullSafe()
    {
        // A code-built TestStep has AdditionalData=null. The rule must not throw
        // and must not produce a finding.
        var tc = TestCaseWith(new TestStep { StepNumber = 1, Action = "Wait", WaitSeconds = 1 });
        var report = new PackValidator().ValidateOne(tc);

        Assert.DoesNotContain(report.Findings, f => f.Code == "STEP_KEY_UNKNOWN");
    }

    // ════════════════════════════════════════════════════════════════
    //  TestRunner integration (OE-6 Engine-Integration)
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void TestRunner_PreRunValidation_AbortsOnError()
    {
        var svc = new StubOrgService();
        var runner = new TestRunner(svc);
        var bad = TestCaseWith(new TestStep
        {
            StepNumber = 1,
            Action = "WaitForRecord",
            Entity = "contacts",
            Filter = new List<FilterCondition>
            {
                new FilterCondition { Field = "_contoso_contactid_value", Operator = "eq", Value = "x" }
            }
        });

        var result = runner.RunAll(new List<TestCase> { bad });

        Assert.Equal(1, result.ErrorCount);
        Assert.Equal(0, result.PassedCount);
        Assert.Equal(0, svc.ExecuteCallCount);
        Assert.Contains("FILTER_FIELD_NOT_LOGICAL", result.Results[0].ErrorMessage ?? "");
    }

    [Fact]
    public void TestRunner_PreRunValidation_WarningDoesNotAbort()
    {
        var svc = new StubOrgService();
        var runner = new TestRunner(svc);
        // Only a warning-level finding (statuscode without statecode). Test must still run.
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "UpdateRecord", Alias = "a",
            Fields = new Dictionary<string, object?> { ["statuscode"] = 5 }
        });
        tc.Id = "WARN-ONLY";

        // Register alias 'a' so UpdateRecord can find it. We mimic this by
        // letting the first step Create instead.
        tc.Steps.Insert(0, new TestStep
        {
            StepNumber = 0, Action = "CreateRecord", Entity = "accounts", Alias = "a",
            Fields = new Dictionary<string, object?> { ["name"] = "x" }
        });

        var result = runner.RunAll(new List<TestCase> { tc });

        // The test runs at least the Create step (no abort), then UpdateRecord
        // would route through the service. The point of this assertion is that
        // the validator's warning did NOT short-circuit the run.
        Assert.NotEqual(TestOutcome.Error, result.Results[0].Outcome);
    }

    [Fact]
    public void TestRunner_PreRunValidation_ErrorMessage_ContainsCodeAndSuggestion()
    {
        var runner = new TestRunner(new StubOrgService());
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecrd",
            Entity = "accounts", Fields = new Dictionary<string, object?>()
        });

        var result = runner.RunAll(new List<TestCase> { tc });

        var msg = result.Results[0].ErrorMessage ?? "";
        Assert.Contains("ACTION_UNKNOWN", msg);
        Assert.Contains("CreateRecord", msg);
    }

    [Fact]
    public void TestRunner_PreRunValidation_AbortsOnObsoleteAssertions()
    {
        // End-to-end: a test-level R10 Error (obsolete top-level assertions[])
        // must abort the run before any service call, just like step-level errors.
        var svc = new StubOrgService();
        var runner = new TestRunner(svc);
        const string json = """
        {
            "id": "OBS-RUN-01", "title": "obsolete assertions abort",
            "steps": [ { "stepNumber": 1, "action": "CreateRecord", "entity": "accounts", "fields": { "name": "x" } } ],
            "assertions": [ { "field": "name", "operator": "Equals", "value": "x" } ]
        }
        """;
        var tc = Newtonsoft.Json.JsonConvert.DeserializeObject<TestCase>(json)!;

        var result = runner.RunAll(new List<TestCase> { tc });

        Assert.Equal(1, result.ErrorCount);
        Assert.Equal(0, svc.ExecuteCallCount);
        Assert.Contains("ASSERTIONS_OBSOLETE", result.Results[0].ErrorMessage ?? "");
    }

    // ════════════════════════════════════════════════════════════════
    //  Helpers
    // ════════════════════════════════════════════════════════════════

    // ════════════════════════════════════════════════════════════════
    //  ALIAS_UNDEFINED (OE-6 Phase 2 symbol-table, Backlog J)
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void AliasUndefined_DanglingRecordRef_FlagsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "Assert", Target = "Record",
            RecordRef = "{contat.id}", Field = "name", Operator = "Equals", Value = "x"
        });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "ALIAS_UNDEFINED");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Contains("contat", finding.Message);
    }

    [Fact]
    public void AliasDefinedBeforeUse_NoAliasFinding()
    {
        var tc = TestCaseWith(
            new TestStep { StepNumber = 1, Action = "CreateRecord", Entity = "accounts", Alias = "acc",
                Fields = new Dictionary<string, object?> { ["name"] = "x" } },
            new TestStep { StepNumber = 2, Action = "Assert", Target = "Record",
                RecordRef = "{acc.id}", Field = "name", Operator = "Equals", Value = "x" });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "ALIAS_UNDEFINED");
    }

    [Fact]
    public void AliasReferencedBeforeDefined_Flags()
    {
        // Definition only in step 2 -> alias is still undefined when step 1 references it.
        var tc = TestCaseWith(
            new TestStep { StepNumber = 1, Action = "Assert", Target = "Record",
                RecordRef = "{acc.id}", Field = "name", Operator = "Equals", Value = "x" },
            new TestStep { StepNumber = 2, Action = "CreateRecord", Entity = "accounts", Alias = "acc",
                Fields = new Dictionary<string, object?> { ["name"] = "x" } });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "ALIAS_UNDEFINED");
        Assert.Equal(1, finding.StepNumber);
    }

    [Fact]
    public void OutputAliasDefinedBeforeUse_NoAliasFinding()
    {
        var tc = TestCaseWith(
            new TestStep { StepNumber = 1, Action = "ExecuteRequest", RequestName = "WhoAmI", OutputAlias = "me" },
            new TestStep { StepNumber = 2, Action = "CreateRecord", Entity = "accounts",
                Fields = new Dictionary<string, object?> { ["name"] = "{me.outputs.UserId}" } });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "ALIAS_UNDEFINED");
    }

    [Fact]
    public void AliasUndefined_SuppressedBySharedContext()
    {
        var tc = new TestCase
        {
            Id = "TC-SC", Title = "shared", SharedContext = "grp1",
            Steps = new List<TestStep> { new TestStep { StepNumber = 1, Action = "Assert", Target = "Record",
                RecordRef = "{external.id}", Field = "name", Operator = "Equals", Value = "x" } }
        };
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "ALIAS_UNDEFINED");
    }

    [Fact]
    public void AliasUndefined_SuppressedByDependsOn()
    {
        var tc = new TestCase
        {
            Id = "TC-DEP", Title = "dep", DependsOn = new List<string> { "TC-OTHER" },
            Steps = new List<TestStep> { new TestStep { StepNumber = 1, Action = "Assert", Target = "Record",
                RecordRef = "{external.id}", Field = "name", Operator = "Equals", Value = "x" } }
        };
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "ALIAS_UNDEFINED");
    }

    [Fact]
    public void NonAliasTokens_NotFlaggedAsUndefined()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "accounts",
            Fields = new Dictionary<string, object?>
            {
                ["name"] = "{GENERATED:company} {TIMESTAMP} {GUID}",
                ["telephone1"] = "{CONTACT_ID}",
                ["description"] = "{ROW:note}"
            }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "ALIAS_UNDEFINED");
    }

    // ── ALIAS_UNDEFINED for {record:x} where the runner unwraps it (ADR-2026-12-02-2334) ──

    public static IEnumerable<object[]> RunnerUnwrappedReferenceSteps()
    {
        yield return new object[] { "UpdateRecord recordRef", new TestStep { StepNumber = 1, Action = "UpdateRecord",
            RecordRef = "{record:ghost}", Fields = new Dictionary<string, object?> { ["name"] = "x" } } };
        yield return new object[] { "DeleteRecord recordRef", new TestStep { StepNumber = 1, Action = "DeleteRecord",
            RecordRef = "{record:ghost}" } };
        yield return new object[] { "WaitForFieldValue recordRef", new TestStep { StepNumber = 1, Action = "WaitForFieldValue",
            RecordRef = "{record:ghost}", Fields = new Dictionary<string, object?> { ["name"] = null }, ExpectedValue = "x" } };
        yield return new object[] { "RetrieveRecord alias", new TestStep { StepNumber = 1, Action = "RetrieveRecord",
            Alias = "{record:ghost}" } };
        yield return new object[] { "Assert Record recordRef", new TestStep { StepNumber = 1, Action = "Assert", Target = "Record",
            RecordRef = "{record:ghost}", Field = "name", Operator = "Equals", Value = "x" } };
        yield return new object[] { "mixed case prefix", new TestStep { StepNumber = 1, Action = "DeleteRecord",
            RecordRef = "{Record:ghost}" } };
        yield return new object[] { "UpdateRecord alias only", new TestStep { StepNumber = 1, Action = "UpdateRecord",
            Alias = "{record:ghost}", Fields = new Dictionary<string, object?> { ["name"] = "x" } } };
    }

    [Theory]
    [MemberData(nameof(RunnerUnwrappedReferenceSteps))]
    public void AliasUndefined_LowercaseRecordPrefixWhereRunnerUnwraps_Flags(string site, TestStep step)
    {
        var finding = AssertSingle(new PackValidator().ValidateOne(TestCaseWith(step)), "ALIAS_UNDEFINED");
        Assert.True(finding.Message.Contains("'ghost'"), $"{site}: {finding.Message}");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
    }

    [Fact]
    public void AliasUndefined_LowercaseRecordPrefixToDefinedAlias_NoFinding()
    {
        var tc = TestCaseWith(
            new TestStep { StepNumber = 1, Action = "CreateRecord", Entity = "accounts", Alias = "acc",
                Fields = new Dictionary<string, object?> { ["name"] = "x" } },
            new TestStep { StepNumber = 2, Action = "UpdateRecord", RecordRef = "{record:acc}",
                Fields = new Dictionary<string, object?> { ["name"] = "y" } },
            new TestStep { StepNumber = 3, Action = "Assert", Target = "Record",
                RecordRef = "{record:acc}", Field = "name", Operator = "Equals", Value = "y" });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "ALIAS_UNDEFINED");
    }

    [Fact]
    public void AliasUndefined_LowercaseRecordPrefixWhereRunnerDoesNotUnwrap_NoAliasFinding()
    {
        // In 'fields' the token goes through the case-sensitive PlaceholderEngine and stays a
        // literal (PLACEHOLDER_UNKNOWN reports that); an UpdateRecord with recordRef never reads
        // its 'alias'. Neither is an alias lookup, so ALIAS_UNDEFINED stays silent.
        var tc = TestCaseWith(
            new TestStep { StepNumber = 1, Action = "CreateRecord", Entity = "accounts", Alias = "acc",
                Fields = new Dictionary<string, object?> { ["description"] = "{record:ghost}" } },
            new TestStep { StepNumber = 2, Action = "UpdateRecord", RecordRef = "{acc.id}", Alias = "{record:ghost}",
                Fields = new Dictionary<string, object?> { ["name"] = "y" } });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "ALIAS_UNDEFINED");
        Assert.Contains(report.Findings, f => f.Code == "PLACEHOLDER_UNKNOWN" && f.StepNumber == 1);
    }

    [Fact]
    public void AliasUndefined_UppercaseRecordPrefixWhereRunnerUnwraps_ReportedOnce()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "Assert", Target = "Record",
            RecordRef = "{RECORD:ghost}", Field = "name", Operator = "Equals", Value = "x"
        });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "ALIAS_UNDEFINED");
        Assert.Contains("'ghost'", finding.Message);
    }

    // ── Record registry model (ADR-2026-12-02-2334, after Codex run 1 and the design question) ──

    private static TestStep CreateStep(int n, string? alias) => new TestStep
    {
        StepNumber = n, Action = "CreateRecord", Entity = "accounts", Alias = alias,
        Fields = new Dictionary<string, object?> { ["name"] = "x" }
    };

    private static TestStep DeleteStep(int n, string recordRef) => new TestStep
    {
        StepNumber = n, Action = "DeleteRecord", RecordRef = recordRef
    };

    private static List<ValidationFinding> AliasFindings(params TestStep[] steps) =>
        new PackValidator().ValidateOne(TestCaseWith(steps)).Findings.Where(f => f.Code == "ALIAS_UNDEFINED").ToList();

    [Fact]
    public void RecordRegistry_HyphenatedAlias_UnwrappedVerbatim()
    {
        var missing = Assert.Single(AliasFindings(DeleteStep(1, "{record:ghost-1}")));
        Assert.Contains("'ghost-1'", missing.Message);
        Assert.Empty(AliasFindings(CreateStep(1, "acc-1"), DeleteStep(2, "{record:acc-1}")));
    }

    [Fact]
    public void RecordRegistry_OutputAliasIsNoRecord()
    {
        var finding = Assert.Single(AliasFindings(
            new TestStep { StepNumber = 1, Action = "ExecuteRequest", RequestName = "WhoAmI", OutputAlias = "result" },
            DeleteStep(2, "{record:result}")));
        Assert.Contains("'result'", finding.Message);
    }

    [Fact]
    public void RecordRegistry_AliasFieldOfUpdateRegistersNothing()
    {
        var finding = Assert.Single(AliasFindings(
            CreateStep(1, "acc"),
            new TestStep { StepNumber = 2, Action = "UpdateRecord", RecordRef = "{record:acc}", Alias = "ghost",
                Fields = new Dictionary<string, object?> { ["name"] = "y" } },
            new TestStep { StepNumber = 3, Action = "RetrieveRecord", Alias = "{record:ghost}" }));
        Assert.Equal(3, finding.StepNumber);
    }

    [Fact]
    public void RecordRegistry_KeysAreNotTrimmed_ButCaseInsensitive()
    {
        Assert.Single(AliasFindings(CreateStep(1, "acc "), DeleteStep(2, "{record:acc}")));
        Assert.Empty(AliasFindings(CreateStep(1, "acc "), DeleteStep(2, "{record:acc }")));
        Assert.Empty(AliasFindings(CreateStep(1, "acc"), DeleteStep(2, "{record:Acc}")));
    }

    [Fact]
    public void RecordRegistry_DefaultNamesOfTheRunner_AreDefined()
    {
        Assert.Empty(AliasFindings(CreateStep(1, null), DeleteStep(2, "{record:record_1}")));
        Assert.Empty(AliasFindings(
            new TestStep { StepNumber = 1, Action = "FindRecord", Entity = "accounts",
                Filter = new List<FilterCondition> { new FilterCondition { Field = "name", Operator = "eq", Value = "x" } } },
            DeleteStep(2, "{record:found_1}")));
        Assert.Empty(AliasFindings(
            new TestStep { StepNumber = 1, Action = "WaitForRecord", Entity = "accounts",
                Filter = new List<FilterCondition> { new FilterCondition { Field = "name", Operator = "eq", Value = "x" } } },
            DeleteStep(2, "{record:found_1}")));
        Assert.Empty(AliasFindings(
            new TestStep { StepNumber = 1, Action = "TrackRecord", Entity = "accounts",
                RecordId = "3f2a1b4e-9c27-40d1-b9a2-0e5fa2c4a1d3" },
            DeleteStep(2, "{record:tracked_1}")));
    }

    [Fact]
    public void RecordRegistry_CreateExpectingFailure_RegistersNothing()
    {
        var withException = CreateStep(1, null);
        withException.ExpectException = new ExpectExceptionSpec { MessageContains = "x" };
        Assert.Single(AliasFindings(withException, DeleteStep(2, "{record:record_1}")));

        var expectFailure = CreateStep(1, null);
        expectFailure.ExpectFailure = true;
        Assert.Single(AliasFindings(expectFailure, DeleteStep(2, "{record:record_1}")));

        var expectSuccess = CreateStep(1, null);
        expectSuccess.ExpectFailure = false;
        Assert.Empty(AliasFindings(expectSuccess, DeleteStep(2, "{record:record_1}")));
    }

    [Fact]
    public void RecordRegistry_TwoUnnumberedSteps_EachReported()
    {
        var findings = AliasFindings(DeleteStep(0, "{record:ghost}"),
            new TestStep { StepNumber = 0, Action = "RetrieveRecord", Alias = "{record:ghost}" });
        Assert.Equal(2, findings.Count);
        Assert.Contains(findings, f => f.Message.Contains("step 1 in list order"));
        Assert.Contains(findings, f => f.Message.Contains("step 2 in list order"));

        // Same for the general text scan, which is where the per-position dedup lives.
        var general = AliasFindings(
            new TestStep { StepNumber = 0, Action = "CreateRecord", Entity = "accounts",
                Fields = new Dictionary<string, object?> { ["description"] = "{ghost.id}" } },
            new TestStep { StepNumber = 0, Action = "CreateRecord", Entity = "accounts",
                Fields = new Dictionary<string, object?> { ["description"] = "{ghost.id}" } });
        Assert.Equal(2, general.Count);
        Assert.Contains(general, f => f.Message.Contains("step 1 in list order"));
        Assert.Contains(general, f => f.Message.Contains("step 2 in list order"));
    }

    [Fact]
    public void RecordRegistry_VirtualRecord_NeverServesNonAssertConsumers()
    {
        // Only the AssertionEngine reads FoundRecords; UpdateRecord/RetrieveRecord look up
        // TestContext.Records, even with 'entity' or a virtual field on the step.
        var env = new TestStep { StepNumber = 1, Action = "RetrieveEnvironmentVariable", Alias = "env",
            SchemaName = "contoso_x" };
        Assert.Single(AliasFindings(env, new TestStep { StepNumber = 2, Action = "UpdateRecord",
            RecordRef = "{record:env}", Entity = "environmentvariablevalue",
            Fields = new Dictionary<string, object?> { ["value"] = "y" } }));
        Assert.Single(AliasFindings(env, new TestStep { StepNumber = 2, Action = "RetrieveRecord",
            Alias = "{record:env}", Entity = "environmentvariablevalue", Field = "value" }));
    }

    [Fact]
    public void PlaceholderUnknown_SilentForTheWholeUnwrappedValue()
    {
        var tc = TestCaseWith(CreateStep(1, "a.b"), DeleteStep(2, "{record:a.b}"));
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "PLACEHOLDER_UNKNOWN");
    }

    [Fact]
    public void RecordRegistry_VirtualRecordOfEnvironmentVariable_OnlyForAssertRecord()
    {
        var env = new TestStep { StepNumber = 1, Action = "RetrieveEnvironmentVariable", Alias = "env",
            SchemaName = "contoso_x" };
        Assert.Empty(AliasFindings(env, new TestStep { StepNumber = 2, Action = "Assert", Target = "Record",
            RecordRef = "{record:env}", Field = "value", Operator = "Equals", Value = "theDefault" }));
        var finding = Assert.Single(AliasFindings(env,
            new TestStep { StepNumber = 2, Action = "RetrieveRecord", Alias = "{record:env}" }));
        Assert.Contains("'env'", finding.Message);

        // Any other field makes the AssertionEngine re-read the record; without 'entity' it needs
        // the name from TestContext.Records, which the virtual record never entered (Codex run 2).
        Assert.Single(AliasFindings(env, new TestStep { StepNumber = 2, Action = "Assert", Target = "Record",
            RecordRef = "{record:env}", Field = "createdon", Operator = "IsNotNull" }));
        Assert.Empty(AliasFindings(env, new TestStep { StepNumber = 2, Action = "Assert", Target = "Record",
            RecordRef = "{record:env}", Entity = "environmentvariablevalue", Field = "createdon", Operator = "IsNotNull" }));
    }

    [Fact]
    public void RecordRegistry_IgnorableCharacterAfterTheBrace_UnwrappedLikeTheRunner()
    {
        // The runner tests the closing brace with the culture-sensitive EndsWith("}") and then cuts
        // the last character; with a soft hyphen behind the brace it looks up 'acc}' (Codex run 2).
        // Whether the current culture ignores U+00AD is environment-dependent, so the expectation
        // follows that same call.
        var value = "{RECORD:acc}­";
#pragma warning disable CA1310
        var runnerUnwraps = value.EndsWith("}");
#pragma warning restore CA1310
        var findings = AliasFindings(CreateStep(1, "acc"), DeleteStep(2, value));
        if (runnerUnwraps)
            Assert.Contains("'acc}'", Assert.Single(findings).Message);
        else
            Assert.Empty(findings);
        Assert.Empty(AliasFindings(CreateStep(1, "acc"), DeleteStep(2, "{RECORD:acc}")));
    }

    [Fact]
    public void RecordRegistry_EmptyAssertReference_NamesTheRealCause()
    {
        var finding = Assert.Single(AliasFindings(CreateStep(1, ""), new TestStep { StepNumber = 2,
            Action = "Assert", Target = "Record", RecordRef = "{record:}", Field = "name", Operator = "Equals", Value = "x" }));
        Assert.Contains("empty reference", finding.Message);
        Assert.DoesNotContain("CreateRecord", finding.Suggestion);
        Assert.Empty(AliasFindings(CreateStep(1, ""), DeleteStep(2, "{record:}")));
    }

    [Theory]
    [InlineData("sharedContext")]
    [InlineData("dependsOn")]
    public void RecordRegistry_EmptyAssertReference_ReportedEvenAcrossTests(string link)
    {
        // Codex run 3: cross-test links switch the alias checks off, but an empty unwrapped Assert
        // reference fails in the AssertionEngine whatever any other test registered.
        TestCase Linked(string recordRef) => new TestCase
        {
            Id = "TC-X", Title = "linked",
            SharedContext = link == "sharedContext" ? "grp1" : null,
            DependsOn = link == "dependsOn" ? new List<string> { "TC-OTHER" } : null,
            Steps = new List<TestStep> { new TestStep { StepNumber = 1, Action = "Assert", Target = "Record",
                RecordRef = recordRef, Field = "name", Operator = "Equals", Value = "x" } }
        };
        var finding = AssertSingle(new PackValidator().ValidateOne(Linked("{record:}")), "ALIAS_UNDEFINED");
        Assert.Contains("empty reference", finding.Message);
        Assert.DoesNotContain(new PackValidator().ValidateOne(Linked("{record:external}")).Findings,
            f => f.Code == "ALIAS_UNDEFINED");
    }

    [Fact]
    public void RecordRegistry_OnlyThePickedPropertyLeavesTheGeneralScan()
    {
        // recordRef resolves against the registry (record_1 is the runner's default name). The same
        // text under 'fields' stays with the unchanged general check, which knows only explicit
        // aliases and therefore still reports it there (its own imprecision, out of scope here).
        var finding = Assert.Single(AliasFindings(CreateStep(1, null),
            new TestStep { StepNumber = 2, Action = "UpdateRecord", RecordRef = "{RECORD:record_1}",
                Fields = new Dictionary<string, object?> { ["description"] = "{RECORD:record_1}" } }));
        Assert.Contains("references alias 'record_1'", finding.Message);
    }

    [Fact]
    public void RecordRegistry_SuggestionNamesRegisteringActions_NotOutputAlias()
    {
        var finding = Assert.Single(AliasFindings(DeleteStep(1, "{record:ghost}")));
        foreach (var action in new[] { "CreateRecord", "FindRecord", "WaitForRecord", "TrackRecord" })
            Assert.Contains(action, finding.Suggestion);
        Assert.DoesNotContain("'outputAlias' on", finding.Suggestion);
    }

    // ════════════════════════════════════════════════════════════════
    //  ENTITY_UNKNOWN / FIELD_UNKNOWN (OE-8 Phase 2 metadata-aware, Backlog J)
    // ════════════════════════════════════════════════════════════════

    private static EntityMetadataCache AccountCache() =>
        EntityMetadataCache.CreateForTesting(new Dictionary<string, Dictionary<string, AttributeTypeCode>>
        {
            ["account"] = new Dictionary<string, AttributeTypeCode>
            {
                ["name"] = AttributeTypeCode.String,
                ["telephone1"] = AttributeTypeCode.String,
                ["statecode"] = AttributeTypeCode.State
            }
        });

    [Fact]
    public void KnownEntityAndFields_WithMetadata_NoMetadataFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "account",
            Fields = new Dictionary<string, object?> { ["name"] = "x", ["telephone1"] = "555" }
        });
        var report = new PackValidator().ValidateOne(tc, AccountCache());
        Assert.DoesNotContain(report.Findings, f => f.Code == "ENTITY_UNKNOWN" || f.Code == "FIELD_UNKNOWN");
    }

    [Fact]
    public void UnknownEntity_WithMetadata_FlagsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "contact",
            Fields = new Dictionary<string, object?> { ["lastname"] = "x" }
        });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc, AccountCache()), "ENTITY_UNKNOWN");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Contains("contact", finding.Message);
    }

    [Fact]
    public void UnknownField_WithMetadata_FlagsWarningWithSuggestion()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "account",
            Fields = new Dictionary<string, object?> { ["naem"] = "x" }
        });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc, AccountCache()), "FIELD_UNKNOWN");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Contains("name", finding.Suggestion);
    }

    [Fact]
    public void UnknownField_WithoutMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "account",
            Fields = new Dictionary<string, object?> { ["naem"] = "x" }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "FIELD_UNKNOWN");
    }

    [Fact]
    public void OdataBindKey_WithMetadata_NotFieldChecked()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "account",
            Fields = new Dictionary<string, object?> { ["primarycontactid@odata.bind"] = "/contacts(x)" }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, AccountCache()).Findings, f => f.Code == "FIELD_UNKNOWN");
    }

    [Fact]
    public void FilterUnknownField_WithMetadata_Flags()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "FindRecord", Entity = "account",
            Filter = new List<FilterCondition> { new FilterCondition { Field = "naem", Operator = "eq", Value = "x" } }
        });
        AssertSingle(new PackValidator().ValidateOne(tc, AccountCache()), "FIELD_UNKNOWN");
    }

    [Fact]
    public void EntityPlaceholder_WithMetadata_NotChecked()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "{ROW:entity}",
            Fields = new Dictionary<string, object?> { ["name"] = "x" }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, AccountCache()).Findings, f => f.Code == "ENTITY_UNKNOWN");
    }

    // ════════════════════════════════════════════════════════════════
    //  OPTIONSET_VALUE_IMPLAUSIBLE / POLYMORPH_TARGET_INVALID (OE-8 Phase 2 rest)
    // ════════════════════════════════════════════════════════════════

    // account: statecode {0,1}, za_accounttype {105710000,105710001},
    //          primarycontactid -> [contact] (single target).
    // contact: parentcustomerid -> [account, contact] (polymorph Customer).
    private static EntityMetadataCache RichCache() =>
        EntityMetadataCache.CreateForTesting(
            new Dictionary<string, Dictionary<string, AttributeTypeCode>>
            {
                ["account"] = new Dictionary<string, AttributeTypeCode>
                {
                    ["name"] = AttributeTypeCode.String,
                    ["statecode"] = AttributeTypeCode.State,
                    ["za_accounttype"] = AttributeTypeCode.Picklist,
                    ["primarycontactid"] = AttributeTypeCode.Lookup
                },
                ["contact"] = new Dictionary<string, AttributeTypeCode>
                {
                    ["lastname"] = AttributeTypeCode.String,
                    ["parentcustomerid"] = AttributeTypeCode.Customer
                }
            },
            optionSetValues: new Dictionary<string, Dictionary<string, HashSet<int>>>
            {
                ["account"] = new Dictionary<string, HashSet<int>>
                {
                    ["statecode"] = new HashSet<int> { 0, 1 },
                    ["za_accounttype"] = new HashSet<int> { 105710000, 105710001 }
                }
            },
            lookupTargets: new Dictionary<string, Dictionary<string, string[]>>
            {
                ["account"] = new Dictionary<string, string[]>
                {
                    ["primarycontactid"] = new[] { "contact" }
                },
                ["contact"] = new Dictionary<string, string[]>
                {
                    ["parentcustomerid"] = new[] { "account", "contact" }
                }
            });

    [Fact]
    public void OptionSetValidValue_WithMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "accounts",
            Fields = new Dictionary<string, object?> { ["name"] = "x", ["za_accounttype"] = 105710001L, ["statecode"] = 1L }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, RichCache()).Findings,
            f => f.Code == "OPTIONSET_VALUE_IMPLAUSIBLE");
    }

    [Fact]
    public void OptionSetInvalidNumericValue_WithMetadata_FlagsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "accounts",
            Fields = new Dictionary<string, object?> { ["za_accounttype"] = 999L }
        });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc, RichCache()), "OPTIONSET_VALUE_IMPLAUSIBLE");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
        Assert.Contains("999", finding.Message);
        Assert.Contains("105710000", finding.Suggestion);
    }

    [Fact]
    public void OptionSetInvalidNumericString_WithMetadata_FlagsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "UpdateRecord", Entity = "account", Alias = "a",
            Fields = new Dictionary<string, object?> { ["statecode"] = "5" }
        });
        AssertSingle(new PackValidator().ValidateOne(tc, RichCache()), "OPTIONSET_VALUE_IMPLAUSIBLE");
    }

    [Fact]
    public void OptionSetPlaceholderValue_WithMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "account",
            Fields = new Dictionary<string, object?> { ["za_accounttype"] = "{src.fields.type}" }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, RichCache()).Findings,
            f => f.Code == "OPTIONSET_VALUE_IMPLAUSIBLE");
    }

    [Fact]
    public void OptionSetLabelValue_WithMetadata_NoFinding()
    {
        // A non-numeric label is not validated here (no false positive on label-style packs).
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "account",
            Fields = new Dictionary<string, object?> { ["za_accounttype"] = "Premium" }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, RichCache()).Findings,
            f => f.Code == "OPTIONSET_VALUE_IMPLAUSIBLE");
    }

    [Fact]
    public void OptionSetValueInQueryAssert_WithMetadata_NotChecked()
    {
        // Only Create/Update field values are checked; filter values may compare labels.
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "Assert", Target = "Query", Entity = "account",
            Filter = new List<FilterCondition> { new FilterCondition { Field = "za_accounttype", Operator = "eq", Value = "999" } },
            Field = "name", Operator = "Equals", Value = "x"
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, RichCache()).Findings,
            f => f.Code == "OPTIONSET_VALUE_IMPLAUSIBLE");
    }

    [Fact]
    public void OptionSetInvalidValue_WithoutMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "account",
            Fields = new Dictionary<string, object?> { ["za_accounttype"] = 999L }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings,
            f => f.Code == "OPTIONSET_VALUE_IMPLAUSIBLE");
    }

    [Fact]
    public void PolymorphValidTarget_WithMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "contacts",
            Fields = new Dictionary<string, object?>
            {
                ["lastname"] = "x",
                ["parentcustomerid_account@odata.bind"] = "/accounts(00000000-0000-0000-0000-000000000001)"
            }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, RichCache()).Findings,
            f => f.Code == "POLYMORPH_TARGET_INVALID");
    }

    [Fact]
    public void PolymorphSuffixBindMismatch_WithMetadata_FlagsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "contacts",
            Fields = new Dictionary<string, object?>
            {
                ["lastname"] = "x",
                ["parentcustomerid_account@odata.bind"] = "/contacts(00000000-0000-0000-0000-000000000001)"
            }
        });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc, RichCache()), "POLYMORPH_TARGET_INVALID");
        Assert.Contains("account", finding.Message);
        Assert.Contains("contact", finding.Message);
    }

    [Fact]
    public void PolymorphInvalidSuffixTarget_WithMetadata_FlagsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "contacts",
            Fields = new Dictionary<string, object?>
            {
                ["lastname"] = "x",
                ["parentcustomerid_lead@odata.bind"] = "/leads(00000000-0000-0000-0000-000000000001)"
            }
        });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc, RichCache()), "POLYMORPH_TARGET_INVALID");
        Assert.Contains("lead", finding.Message);
    }

    [Fact]
    public void DirectLookupValidTarget_WithMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "accounts",
            Fields = new Dictionary<string, object?>
            {
                ["name"] = "x",
                ["primarycontactid@odata.bind"] = "/contacts(00000000-0000-0000-0000-000000000001)"
            }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, RichCache()).Findings,
            f => f.Code == "POLYMORPH_TARGET_INVALID");
    }

    [Fact]
    public void DirectLookupWrongTarget_WithMetadata_FlagsWarning()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "accounts",
            Fields = new Dictionary<string, object?>
            {
                ["name"] = "x",
                ["primarycontactid@odata.bind"] = "/accounts(00000000-0000-0000-0000-000000000001)"
            }
        });
        var finding = AssertSingle(new PackValidator().ValidateOne(tc, RichCache()), "POLYMORPH_TARGET_INVALID");
        Assert.Contains("primarycontactid", finding.Message);
    }

    [Fact]
    public void PolymorphUnknownNavProperty_WithMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "accounts",
            Fields = new Dictionary<string, object?>
            {
                ["name"] = "x",
                ["foobar@odata.bind"] = "/accounts(00000000-0000-0000-0000-000000000001)"
            }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, RichCache()).Findings,
            f => f.Code == "POLYMORPH_TARGET_INVALID");
    }

    [Fact]
    public void PolymorphPlaceholderBindValue_WithMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "contacts",
            Fields = new Dictionary<string, object?>
            {
                ["lastname"] = "x",
                ["parentcustomerid_account@odata.bind"] = "/accounts({acc.id})"
            }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc, RichCache()).Findings,
            f => f.Code == "POLYMORPH_TARGET_INVALID");
    }

    [Fact]
    public void PolymorphInvalidTarget_WithoutMetadata_NoFinding()
    {
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "CreateRecord", Entity = "contacts",
            Fields = new Dictionary<string, object?>
            {
                ["lastname"] = "x",
                ["parentcustomerid_account@odata.bind"] = "/contacts(00000000-0000-0000-0000-000000000001)"
            }
        });
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings,
            f => f.Code == "POLYMORPH_TARGET_INVALID");
    }

    // ════════════════════════════════════════════════════════════════
    //  CONDITION_MALFORMED (ADR-0011 Phase 4)
    // ════════════════════════════════════════════════════════════════

    private static TestStep ConditionalWait(StepCondition cond) => new TestStep
    {
        StepNumber = 1, Action = "Wait", WaitSeconds = 1, Condition = cond
    };

    [Fact]
    public void Condition_Empty_IsError()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition()));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void Condition_ValidSingleClause_NoFinding()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition { Left = "true", Operator = "Equals", Right = "true" }));
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "CONDITION_MALFORMED");
    }

    [Fact]
    public void Condition_UnknownOperator_IsErrorWithSuggestion()
    {
        // 'Equalz' is Levenshtein distance 1 from 'Equals'.
        var tc = TestCaseWith(ConditionalWait(new StepCondition { Left = "true", Operator = "Equalz", Right = "false" }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.Contains("Equals", finding.Suggestion);
    }

    [Fact]
    public void Condition_MissingOperator_IsError()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition { Left = "true", Right = "false" }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void Condition_MissingLeft_IsError()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition { Operator = "Equals", Right = "true" }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.Contains("left", finding.Message);
    }

    [Fact]
    public void Condition_ValueOperatorWithoutRight_IsWarning()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition { Left = "true", Operator = "Equals" }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Warning, finding.Severity);
    }

    [Fact]
    public void Condition_IsNullWithoutRight_Ok()
    {
        // IsNull/IsNotNull legitimately have no right side.
        var tc = TestCaseWith(ConditionalWait(new StepCondition { Left = "someValue", Operator = "IsNull" }));
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "CONDITION_MALFORMED");
    }

    [Fact]
    public void Condition_MixedSingleAndAll_IsError()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition
        {
            Left = "true", Operator = "Equals", Right = "true",
            All = new List<StepConditionClause> { new StepConditionClause { Left = "a", Operator = "Equals", Right = "b" } }
        }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
        Assert.Contains("mixes", finding.Message);
    }

    [Fact]
    public void Condition_MixedAllAndAny_IsError()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition
        {
            All = new List<StepConditionClause> { new StepConditionClause { Left = "a", Operator = "Equals", Right = "b" } },
            Any = new List<StepConditionClause> { new StepConditionClause { Left = "c", Operator = "Equals", Right = "d" } }
        }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void Condition_EmptyAll_IsError()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition { All = new List<StepConditionClause>() }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void Condition_EmptyAny_IsError()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition { Any = new List<StepConditionClause>() }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Equal(ValidationSeverity.Error, finding.Severity);
    }

    [Fact]
    public void Condition_ValidAll_NoFinding()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition
        {
            All = new List<StepConditionClause>
            {
                new StepConditionClause { Left = "true", Operator = "Equals", Right = "true" },
                new StepConditionClause { Left = "x", Operator = "IsNotNull" }
            }
        }));
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "CONDITION_MALFORMED");
    }

    [Fact]
    public void Condition_ValidAny_NoFinding()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition
        {
            Any = new List<StepConditionClause> { new StepConditionClause { Left = "true", Operator = "Equals", Right = "true" } }
        }));
        Assert.DoesNotContain(new PackValidator().ValidateOne(tc).Findings, f => f.Code == "CONDITION_MALFORMED");
    }

    [Fact]
    public void Condition_ClauseInAllUnknownOperator_IsError()
    {
        var tc = TestCaseWith(ConditionalWait(new StepCondition
        {
            All = new List<StepConditionClause>
            {
                new StepConditionClause { Left = "a", Operator = "Equals", Right = "b" },
                new StepConditionClause { Left = "c", Operator = "Bogus", Right = "d" }
            }
        }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "CONDITION_MALFORMED");
        Assert.Contains("all[1]", finding.Message);
    }

    [Fact]
    public void Condition_UndefinedAlias_FlaggedByAliasUndefined()
    {
        // The "alias not loaded" hint required by ADR-0011 Phase 4 is delivered by the
        // existing ALIAS_UNDEFINED rule: the whole step (incl. condition.left/right) is
        // serialized and scanned for alias references.
        var tc = TestCaseWith(ConditionalWait(new StepCondition
        {
            Left = "{wbcfg.fields.contoso_writebacktocontact}", Operator = "Equals", Right = "true"
        }));
        var finding = AssertSingle(new PackValidator().ValidateOne(tc), "ALIAS_UNDEFINED");
        Assert.Contains("wbcfg", finding.Message);
    }

    [Fact]
    public void Condition_AliasDefinedBeforeUse_NoFinding()
    {
        // Realistic ADR-0011 shape: a prior FindRecord defines the config alias, then a
        // conditional step references it. No CONDITION_MALFORMED and no ALIAS_UNDEFINED.
        var tc = TestCaseWith(
            new TestStep { StepNumber = 1, Action = "FindRecord", Entity = "contoso_fg_fieldconfigs", Alias = "wbcfg",
                Filter = new List<FilterCondition> { new FilterCondition { Field = "contoso_name", Operator = "eq", Value = "x" } } },
            new TestStep { StepNumber = 2, Action = "Wait", WaitSeconds = 1,
                Condition = new StepCondition { Left = "{wbcfg.fields.contoso_writebacktocontact}", Operator = "Equals", Right = "true" } });
        var report = new PackValidator().ValidateOne(tc);
        Assert.DoesNotContain(report.Findings, f => f.Code == "CONDITION_MALFORMED" || f.Code == "ALIAS_UNDEFINED");
    }

    [Fact]
    public void TestRunner_PreRunValidation_AbortsOnMalformedCondition()
    {
        // A malformed condition (unknown operator) is an Error finding; the pre-run
        // validator must abort before any service call, mirroring the runtime throw.
        var svc = new StubOrgService();
        var runner = new TestRunner(svc);
        var tc = TestCaseWith(new TestStep
        {
            StepNumber = 1, Action = "Wait", WaitSeconds = 1,
            Condition = new StepCondition { Left = "true", Operator = "Bogus", Right = "false" }
        });
        tc.Id = "COND-RUN-01";

        var result = runner.RunAll(new List<TestCase> { tc });

        Assert.Equal(1, result.ErrorCount);
        Assert.Equal(0, svc.ExecuteCallCount);
        Assert.Contains("CONDITION_MALFORMED", result.Results[0].ErrorMessage ?? "");
    }

    private static TestCase TestCaseWith(params TestStep[] steps) => new TestCase
    {
        Id = "TC-PV-01",
        Title = "pack validator test",
        Enabled = true,
        Steps = new List<TestStep>(steps)
    };

    private static ValidationFinding AssertSingle(ValidationReport report, string code)
    {
        var matches = report.Findings.Where(f => f.Code == code).ToList();
        Assert.Single(matches);
        return matches[0];
    }

    /// <summary>
    /// Minimal IOrganizationService double that just counts Execute calls.
    /// Used to prove the pre-run validator aborts before any service call.
    /// </summary>
    private sealed class StubOrgService : IOrganizationService
    {
        public int ExecuteCallCount { get; private set; }

        public OrganizationResponse Execute(OrganizationRequest request)
        {
            ExecuteCallCount++;
            // Return a minimal response so the runner can proceed if it reaches here.
            return new OrganizationResponse();
        }

        public Guid Create(Entity entity) { ExecuteCallCount++; return Guid.NewGuid(); }
        public Entity Retrieve(string entityName, Guid id, Microsoft.Xrm.Sdk.Query.ColumnSet columnSet) { ExecuteCallCount++; return new Entity(entityName, id); }
        public void Update(Entity entity) { ExecuteCallCount++; }
        public void Delete(string entityName, Guid id) { ExecuteCallCount++; }
        public Microsoft.Xrm.Sdk.EntityCollection RetrieveMultiple(Microsoft.Xrm.Sdk.Query.QueryBase query) { ExecuteCallCount++; return new Microsoft.Xrm.Sdk.EntityCollection(); }
        public void Associate(string entityName, Guid entityId, Microsoft.Xrm.Sdk.Relationship relationship, Microsoft.Xrm.Sdk.EntityReferenceCollection relatedEntities) { ExecuteCallCount++; }
        public void Disassociate(string entityName, Guid entityId, Microsoft.Xrm.Sdk.Relationship relationship, Microsoft.Xrm.Sdk.EntityReferenceCollection relatedEntities) { ExecuteCallCount++; }
    }
}
