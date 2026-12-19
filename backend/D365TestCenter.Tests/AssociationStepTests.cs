using System;
using System.Collections.Generic;
using System.Linq;
using D365TestCenter.Core;
using D365TestCenter.Core.Validation;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Xunit;

namespace D365TestCenter.Tests;

/// <summary>
/// AssociateRecord / DisassociateRecord: N:N links between registered records in one
/// Associate or Disassociate request, plus the pack validator rules for both actions.
/// Before this change neither action existed and ExecuteRequest had no $type for
/// EntityReferenceCollection or Relationship.
/// </summary>
public class AssociationStepTests
{
    private static readonly Guid OrderId = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Sample1 = new("20000000-0000-0000-0000-000000000001");
    private static readonly Guid Sample2 = new("20000000-0000-0000-0000-000000000002");

    // ── Request building ─────────────────────────────────────────────────

    [Fact]
    public void Associate_BuildsOneRequest_WithAllRelatedRecords()
    {
        var runner = new TestRunner(new RecordingService());
        var ctx = Context();

        var req = runner.BuildAssociationRequest(new TestStep
        {
            Action = "AssociateRecord",
            RecordRef = "{RECORD:order}",
            Relationship = "contoso_order_sample",
            Related = new List<string> { "sample1", "{RECORD:sample2}" }
        }, ctx);

        var a = Assert.IsType<AssociateRequest>(req);
        Assert.Equal(new EntityReference("contoso_order", OrderId).Id, a.Target.Id);
        Assert.Equal("contoso_order", a.Target.LogicalName);
        Assert.Equal("contoso_order_sample", a.Relationship.SchemaName);
        Assert.Null(a.Relationship.PrimaryEntityRole);
        Assert.Equal(new[] { Sample1, Sample2 }, a.RelatedEntities.Select(r => r.Id));
        Assert.All(a.RelatedEntities, r => Assert.Equal("contoso_sample", r.LogicalName));
    }

    [Fact]
    public void Disassociate_BuildsDisassociateRequest_FromAlias()
    {
        var runner = new TestRunner(new RecordingService());

        var req = runner.BuildAssociationRequest(new TestStep
        {
            Action = "DisassociateRecord",
            Alias = "order",
            Relationship = "contoso_order_sample",
            Related = new List<string> { "sample2" }
        }, Context());

        var d = Assert.IsType<DisassociateRequest>(req);
        Assert.Equal(OrderId, d.Target.Id);
        Assert.Equal(Sample2, d.RelatedEntities.Single().Id);
    }

    [Fact]
    public void Associate_SelfReferencing_SetsPrimaryEntityRole()
    {
        var runner = new TestRunner(new RecordingService());
        var ctx = Context();
        ctx.Records["sample3"] = ("contoso_sample", Guid.NewGuid());

        var req = (AssociateRequest)runner.BuildAssociationRequest(new TestStep
        {
            Action = "AssociateRecord",
            RecordRef = "sample1",
            Relationship = "contoso_sample_sample",
            Related = new List<string> { "sample3" }
        }, ctx);

        Assert.Equal(EntityRole.Referencing, req.Relationship.PrimaryEntityRole);
    }

    [Theory]
    [InlineData(null, "order", "sample1", "relationship")]
    [InlineData("contoso_order_sample", null, "sample1", "recordRef")]
    [InlineData("contoso_order_sample", "order", null, "related")]
    [InlineData("contoso_order_sample", "order", "ghost", "ghost")]
    public void Associate_MissingOrUnknownInput_IsAnError(string? relationship, string? recordRef, string? related, string expectedInMessage)
    {
        var runner = new TestRunner(new RecordingService());
        var step = new TestStep
        {
            Action = "AssociateRecord",
            RecordRef = recordRef,
            Relationship = relationship,
            Related = related == null ? null : new List<string> { related }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => runner.BuildAssociationRequest(step, Context()));
        Assert.Contains(expectedInMessage, ex.Message);
    }

    // ── End to end through RunAll ────────────────────────────────────────

    [Fact]
    public void RunAll_Associate_ExecutesRequest_AndCleanupStillDeletesTheRecords()
    {
        var svc = new RecordingService();
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { AssociateTest() });

        Assert.Equal(0, result.FailedCount + result.ErrorCount);
        var a = Assert.Single(svc.Requests.OfType<AssociateRequest>());
        Assert.Equal(2, a.RelatedEntities.Count);
        // The association adds nothing to the cleanup list: the three tracked records are
        // deleted as before (the platform removes their N:N rows with them).
        Assert.Equal(3, svc.Deleted.Count);
        Assert.Contains(("contoso_order", OrderId), svc.Deleted);
    }

    [Fact]
    public void RunAll_Associate_UnknownRelatedAlias_FailsTheTest_NoRequestSent()
    {
        var svc = new RecordingService();
        var runner = new TestRunner(svc);
        var test = AssociateTest();
        test.Steps[3].Related = new List<string> { "sample1", "ghost" };

        var result = runner.RunAll(new List<TestCase> { test });

        Assert.Equal(1, result.FailedCount + result.ErrorCount);
        Assert.Empty(svc.Requests.OfType<AssociateRequest>());
    }

    [Fact]
    public void RunAll_Associate_WithExpectException_GoesThroughSandboxBoundary()
    {
        var svc = new RecordingService { FaultOnExecuteMultiple = true };
        var runner = new TestRunner(svc);
        var test = AssociateTest();
        test.Steps[3].ExpectException = new ExpectExceptionSpec { MessageContains = "duplicate" };

        var result = runner.RunAll(new List<TestCase> { test });

        Assert.Equal(0, result.FailedCount + result.ErrorCount);
        var em = Assert.Single(svc.Requests.OfType<ExecuteMultipleRequest>());
        Assert.IsType<AssociateRequest>(em.Requests.Single());
    }

    // ── Pack validator ───────────────────────────────────────────────────

    [Fact]
    public void Validator_ValidAssociateStep_HasNoErrorAndNoAliasWarning()
    {
        var report = new PackValidator().ValidateOne(AssociateTest());

        Assert.DoesNotContain(report.Findings, f => f.Code == "ACTION_UNKNOWN");
        Assert.DoesNotContain(report.Findings, f => f.Code == "ASSOCIATION_MISSING_FIELDS");
        Assert.DoesNotContain(report.Findings, f => f.Code == "ALIAS_UNDEFINED");
        Assert.DoesNotContain(report.Findings, f => f.Code == "STEP_KEY_UNKNOWN");
    }

    [Fact]
    public void Validator_AssociateWithoutRelationship_IsAnError()
    {
        var test = AssociateTest();
        test.Steps[3].Relationship = null;

        var report = new PackValidator().ValidateOne(test);

        Assert.Contains(report.Findings, f => f.Code == "ASSOCIATION_MISSING_FIELDS" && f.Severity == ValidationSeverity.Error);
    }

    [Fact]
    public void Validator_UnknownRelatedAlias_IsAliasUndefined()
    {
        var test = AssociateTest();
        test.Steps[3].Related = new List<string> { "sample1", "ghost" };

        var report = new PackValidator().ValidateOne(test);

        Assert.Contains(report.Findings, f => f.Code == "ALIAS_UNDEFINED" && f.Message.Contains("'ghost'"));
    }

    [Fact]
    public void Validator_RecordWrapperInRelated_OneFindingOnly_AndAnyCaseIsNoPlaceholderWarning()
    {
        var test = AssociateTest();
        test.Steps[3].Related = new List<string> { "{RECORD:ghost}", "{record:sample1}" };

        var report = new PackValidator().ValidateOne(test);

        Assert.Single(report.Findings, f => f.Code == "ALIAS_UNDEFINED");
        Assert.DoesNotContain(report.Findings, f => f.Code == "PLACEHOLDER_UNKNOWN");
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static TestContext Context()
    {
        var ctx = new TestContext { TestId = "ASSOC" };
        ctx.Records["order"] = ("contoso_order", OrderId);
        ctx.Records["sample1"] = ("contoso_sample", Sample1);
        ctx.Records["sample2"] = ("contoso_sample", Sample2);
        return ctx;
    }

    /// <summary>Three TrackRecord steps register known ids, step 4 associates them.</summary>
    private static TestCase AssociateTest() => new()
    {
        Id = "ASSOC-RUN",
        Title = "associate order with samples",
        Enabled = true,
        Steps = new List<TestStep>
        {
            new() { StepNumber = 1, Action = "TrackRecord", Entity = "contoso_order", RecordId = OrderId.ToString(), Alias = "order" },
            new() { StepNumber = 2, Action = "TrackRecord", Entity = "contoso_sample", RecordId = Sample1.ToString(), Alias = "sample1" },
            new() { StepNumber = 3, Action = "TrackRecord", Entity = "contoso_sample", RecordId = Sample2.ToString(), Alias = "sample2" },
            new()
            {
                StepNumber = 4, Action = "AssociateRecord", RecordRef = "{RECORD:order}",
                Relationship = "contoso_order_sample", Related = new List<string> { "sample1", "{RECORD:sample2}" }
            }
        }
    };

    private sealed class RecordingService : IOrganizationService
    {
        public bool FaultOnExecuteMultiple { get; set; }
        public List<OrganizationRequest> Requests { get; } = new();
        public List<(string Entity, Guid Id)> Deleted { get; } = new();

        public OrganizationResponse Execute(OrganizationRequest request)
        {
            Requests.Add(request);
            if (request is ExecuteMultipleRequest && FaultOnExecuteMultiple)
            {
                var emResp = new ExecuteMultipleResponse();
                emResp.Results["Responses"] = new ExecuteMultipleResponseItemCollection
                {
                    new ExecuteMultipleResponseItem
                    {
                        RequestIndex = 0,
                        Fault = new OrganizationServiceFault { ErrorCode = unchecked((int)0x80040237), Message = "Cannot insert duplicate key." }
                    }
                };
                return emResp;
            }
            return new OrganizationResponse();
        }

        public void Delete(string entityName, Guid id) => Deleted.Add((entityName, id));
        public Guid Create(Entity entity) => throw new NotImplementedException();
        public void Update(Entity entity) => throw new NotImplementedException();
        public void Associate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities)
            => throw new NotImplementedException();
        public void Disassociate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities)
            => throw new NotImplementedException();
        public Entity Retrieve(string entityName, Guid id, Microsoft.Xrm.Sdk.Query.ColumnSet columnSet)
            => throw new NotImplementedException();
        public EntityCollection RetrieveMultiple(Microsoft.Xrm.Sdk.Query.QueryBase query) => new();
    }
}
