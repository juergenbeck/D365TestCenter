using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using D365TestCenter.Core;
using Microsoft.Xrm.Sdk;
using Xunit;

namespace D365TestCenter.Tests;

/// <summary>
/// Placeholders in BrowserAction steps and the connection placeholders {ORG_URL} and
/// {CURRENT_USER_ID}. Before this change TestRunner passed the step unchanged to the
/// executor, so '{rec.id}' in a URL reached the browser as a literal.
/// </summary>
public class BrowserActionPlaceholderTests
{
    private static readonly Guid UserId = new("11111111-2222-3333-4444-555555555555");
    private static readonly Guid RecId = new("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    // ── Resolution of the seven BrowserAction fields ─────────────────────

    [Fact]
    public void ResolveBrowserActionStep_ResolvesAllSevenFields_AndKeepsTheDefinition()
    {
        var runner = new TestRunner(new WhoAmIOrgService(UserId)) { OrganizationUrl = "https://contoso.crm4.dynamics.com/" };
        var ctx = Context(runner);
        ctx.Records["rec"] = ("account", RecId);

        var step = new TestStep
        {
            Action = "BrowserAction",
            Operation = "navigate",
            Url = "{ORG_URL}/main.aspx?pagetype=entityrecord&etn=account&id={rec.id}",
            Expression = "() => Xrm.Page.data.entity.getId() === '{RECORD:rec}' && ({ok: true}).ok",
            Value = "{CURRENT_USER_ID}",
            Selector = "[data-id='{TESTID}']",
            FallbackSelector = "#f-{rec.id}",
            WaitForSelector = "[aria-label='{TESTID}']",
            Name = "bild-{TESTID}"
        };

        var resolved = runner.ResolveBrowserActionStep(step, ctx);

        Assert.Equal($"https://contoso.crm4.dynamics.com/main.aspx?pagetype=entityrecord&etn=account&id={RecId}", resolved.Url);
        Assert.Equal($"() => Xrm.Page.data.entity.getId() === '{RecId}' && ({{ok: true}}).ok", resolved.Expression);
        Assert.Equal(UserId.ToString(), resolved.Value);
        Assert.Equal("[data-id='UI-PH-1']", resolved.Selector);
        Assert.Equal($"#f-{RecId}", resolved.FallbackSelector);
        Assert.Equal("[aria-label='UI-PH-1']", resolved.WaitForSelector);
        Assert.Equal("bild-UI-PH-1", resolved.Name);

        // The definition is untouched, so the next data row resolves afresh.
        Assert.Equal("{ORG_URL}/main.aspx?pagetype=entityrecord&etn=account&id={rec.id}", step.Url);
        Assert.Equal("{CURRENT_USER_ID}", step.Value);
    }

    [Theory]
    [InlineData("url")]
    [InlineData("value")]
    [InlineData("selector")]
    [InlineData("fallbackSelector")]
    [InlineData("waitForSelector")]
    [InlineData("name")]
    [InlineData("expression")]
    public void ResolveBrowserActionStep_UnknownAlias_IsAnErrorInEveryField(string field)
    {
        var runner = new TestRunner(new WhoAmIOrgService(UserId));
        var ctx = Context(runner);
        var step = new TestStep { Action = "BrowserAction", Operation = "navigate" };
        const string raw = "x-{ghost.id}";
        switch (field)
        {
            case "url": step.Url = raw; break;
            case "value": step.Value = raw; break;
            case "selector": step.Selector = raw; break;
            case "fallbackSelector": step.FallbackSelector = raw; break;
            case "waitForSelector": step.WaitForSelector = raw; break;
            case "name": step.Name = raw; break;
            case "expression": step.Expression = raw; break;
        }

        var ex = Assert.Throws<InvalidOperationException>(() => runner.ResolveBrowserActionStep(step, ctx));
        Assert.Contains($"BrowserAction '{field}'", ex.Message);
        Assert.Contains("{ghost.id}", ex.Message);
    }

    [Fact]
    public void ResolveBrowserActionStep_TypoInUrl_IsAnError()
    {
        var runner = new TestRunner(new WhoAmIOrgService(UserId));
        var step = new TestStep { Action = "BrowserAction", Operation = "navigate", Url = "https://x.invalid/?t={TIMESTMAP}" };

        var ex = Assert.Throws<InvalidOperationException>(() => runner.ResolveBrowserActionStep(step, Context(runner)));
        Assert.Contains("{TIMESTMAP}", ex.Message);
    }

    [Fact]
    public void ResolveBrowserActionStep_JavaScriptBracesInExpression_StayCode()
    {
        var runner = new TestRunner(new WhoAmIOrgService(UserId));
        var step = new TestStep
        {
            Action = "BrowserAction",
            Operation = "evaluate",
            Expression = "() => { const a = 1; return ({a}).a; }"
        };

        var resolved = runner.ResolveBrowserActionStep(step, Context(runner));

        Assert.Equal(step.Expression, resolved.Expression);
    }

    [Fact]
    public void ResolveBrowserActionStep_TemplateLiteralInExpression_StaysCode()
    {
        var runner = new TestRunner(new WhoAmIOrgService(UserId));
        var step = new TestStep
        {
            Action = "BrowserAction",
            Operation = "evaluate",
            Expression = "() => [...document.querySelectorAll('[id]')].map(el => `${el.id}`).length > 0"
        };

        var resolved = runner.ResolveBrowserActionStep(step, Context(runner));

        Assert.Equal(step.Expression, resolved.Expression);
    }

    // ── End to end through RunAll: the executor sees the resolved step ──

    [Fact]
    public void RunAll_BrowserAction_ExecutorReceivesResolvedUrl()
    {
        var executor = new RecordingExecutor();
        var runner = new TestRunner(new WhoAmIOrgService(UserId), executor) { OrganizationUrl = "https://contoso.crm4.dynamics.com" };

        var result = runner.RunAll(new List<TestCase> { OneStepTest("UI-PH-RUN-1", "{ORG_URL}/main.aspx?etn=systemuser&id={CURRENT_USER_ID}") });

        Assert.Equal(0, result.FailedCount + result.ErrorCount);
        Assert.Single(executor.Steps);
        Assert.Equal($"https://contoso.crm4.dynamics.com/main.aspx?etn=systemuser&id={UserId}", executor.Steps[0].Url);
    }

    [Fact]
    public void RunAll_BrowserAction_UnresolvedPlaceholder_FailsTheTest_ExecutorNotCalled()
    {
        var executor = new RecordingExecutor();
        var runner = new TestRunner(new WhoAmIOrgService(UserId), executor);

        var result = runner.RunAll(new List<TestCase> { OneStepTest("UI-PH-RUN-2", "https://x.invalid/?id={ghost.id}") });

        Assert.Equal(1, result.FailedCount + result.ErrorCount);
        Assert.Empty(executor.Steps);
        Assert.Contains("{ghost.id}", result.Results.Single().ErrorMessage ?? string.Join(" ", result.Results.Single().StepResults.Select(s => s.Message)));
    }

    [Fact]
    public void RunAll_DataRows_EachRowResolvesItsOwnValue()
    {
        var executor = new RecordingExecutor();
        var runner = new TestRunner(new WhoAmIOrgService(UserId), executor);
        var test = OneStepTest("UI-PH-RUN-3", "https://x.invalid/?q={ROW:q}");
        test.DataRows = new List<Dictionary<string, object?>>
        {
            new() { ["q"] = "eins" },
            new() { ["q"] = "zwei" }
        };

        runner.RunAll(new List<TestCase> { test });

        Assert.Equal(new[] { "https://x.invalid/?q=eins", "https://x.invalid/?q=zwei" }, executor.Steps.Select(s => s.Url));
    }

    // ── {ORG_URL} and {CURRENT_USER_ID} in the engine ───────────────────

    [Fact]
    public void Engine_OrgUrl_WithoutValue_IsAnError()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new PlaceholderEngine().Resolve("{ORG_URL}/main.aspx", new TestContext { TestId = "T" }));
        Assert.Contains("{ORG_URL}", ex.Message);
    }

    [Fact]
    public void Engine_CurrentUserId_WithoutProvider_IsAnError()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new PlaceholderEngine().Resolve("{CURRENT_USER_ID}", new TestContext { TestId = "T" }));
        Assert.Contains("{CURRENT_USER_ID}", ex.Message);
    }

    [Fact]
    public void Runner_CurrentUserId_WhoAmIOncePerRunner_AndEmptyIdIsAnError()
    {
        var svc = new WhoAmIOrgService(UserId);
        var runner = new TestRunner(svc);
        var ctx = Context(runner);
        var engine = new PlaceholderEngine();

        Assert.Equal(UserId.ToString(), engine.Resolve("{CURRENT_USER_ID}", ctx));
        Assert.Equal(UserId.ToString(), engine.Resolve("{CURRENT_USER_ID}", ctx));
        Assert.Equal(1, svc.WhoAmICalls);

        var empty = new TestRunner(new WhoAmIOrgService(Guid.Empty));
        Assert.Throws<InvalidOperationException>(() => engine.Resolve("{CURRENT_USER_ID}", Context(empty)));
    }

    [Fact]
    public void Engine_NewNames_AreKnownToTheValidatorRule()
    {
        Assert.True(PlaceholderEngine.IsKnownPlaceholder("{ORG_URL}"));
        Assert.True(PlaceholderEngine.IsKnownPlaceholder("{CURRENT_USER_ID}"));
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    /// <summary>A context wired like the runner wires it for a test case.</summary>
    private static TestContext Context(TestRunner runner) => new()
    {
        TestId = "UI-PH-1",
        OrganizationUrl = runner.OrganizationUrl,
        CurrentUserIdProvider = runner.GetCurrentUserId
    };

    private static TestCase OneStepTest(string id, string url) => new()
    {
        Id = id,
        Title = id,
        Enabled = true,
        Steps = new List<TestStep>
        {
            new() { StepNumber = 1, Action = "BrowserAction", Operation = "navigate", Url = url }
        }
    };

    private sealed class RecordingExecutor : IBrowserActionExecutor
    {
        public List<TestStep> Steps { get; } = new();
        public StepDiagnostics? LastDiagnostics => null;
        public Task ExecuteAsync(TestStep step, TestContext ctx) { Steps.Add(step); return Task.CompletedTask; }
        public void Dispose() { }
    }

    private sealed class WhoAmIOrgService : IOrganizationService
    {
        private readonly Guid _userId;
        public int WhoAmICalls { get; private set; }
        public WhoAmIOrgService(Guid userId) => _userId = userId;

        public OrganizationResponse Execute(OrganizationRequest request)
        {
            var response = new OrganizationResponse();
            if (request.RequestName == "WhoAmI")
            {
                WhoAmICalls++;
                response.Results["UserId"] = _userId;
            }
            return response;
        }

        public Guid Create(Entity entity) => throw new NotImplementedException();
        public void Update(Entity entity) => throw new NotImplementedException();
        public void Delete(string entityName, Guid id) => throw new NotImplementedException();
        public void Associate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities)
            => throw new NotImplementedException();
        public void Disassociate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities)
            => throw new NotImplementedException();
        public Entity Retrieve(string entityName, Guid id, Microsoft.Xrm.Sdk.Query.ColumnSet columnSet)
            => throw new NotImplementedException();
        public EntityCollection RetrieveMultiple(Microsoft.Xrm.Sdk.Query.QueryBase query) => new();
    }
}
