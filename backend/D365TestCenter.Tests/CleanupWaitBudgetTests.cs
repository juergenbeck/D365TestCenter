using System;
using System.Collections.Generic;
using System.Linq;
using D365TestCenter.Core;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Xunit;

namespace D365TestCenter.Tests;

/// <summary>
/// Pins the overall wait budget of the final cleanup (ADR-2026-11-29-0557): all voluntary
/// waits of one test case's cleanup (follow-up attempts on tracked records and follow-up rounds on
/// declared children) share one budget of 15 s. The explicit DeleteRecord step is outside the budget.
/// The sleep function is replaced by a recorder, so the budget is checked to the millisecond without
/// real waiting.
/// </summary>
public class CleanupWaitBudgetTests
{
    private const string Sql547 =
        "Sql error: Statement conflicted with a constraint. The DELETE statement conflicted with the REFERENCE constraint. " +
        "The statement has been terminated. CRM ErrorCode: -2147185375 Sql ErrorCode: -2146232060 Sql Number: 547";

    [Fact]
    public void CleanupWaitBudget_ManyRecordsWithPersistentTransientConflict_TotalWaitStaysWithinBudget()
    {
        // Ten records, each delete fails with a transient-looking conflict forever. Without a budget
        // the cleanup would wait 1+2+3 s per record, 60 s in total.
        var svc = new BudgetService();
        var waits = new List<int>();
        var runner = new TestRunner(svc) { Sleep = waits.Add };

        var result = runner.RunAll(new List<TestCase> { ManyRecordsCase("BUDGET01", 10, "contoso_dauerhaft") });

        Assert.True(waits.Sum() <= 15000, $"Wartezeit {waits.Sum()} ms überschreitet das Budget");
        Assert.Equal(15000, waits.Sum());   // 1+2+3, 1+2+3, 1+2: the budget is used up exactly
        Assert.Equal(10, svc.Ids("contoso_dauerhaft").Count(id => svc.Attempts[id] >= 1)); // every record got its first attempt
        Assert.Equal(10, result.CleanupFailedCount);
        var cleanup = Assert.Single(result.Results[0].StepResults, s => s.Action == "Cleanup");
        Assert.Contains("Wartebudget des Aufräumens von 15 s erschöpft", result.FullLog);
        Assert.Equal("Cleanup: 0 gelöscht, 10 fehlgeschlagen", cleanup.Description);
        // The first error came after three regular retries; the stored message must still say that the
        // budget cut later retries short (worker model: the message is the only retrievable place).
        Assert.Contains("Wartebudget des Aufräumens von 15 s erschöpft", cleanup.Message);
        // The hint belongs exactly to the records whose retries the budget cut short: records 1 and 2
        // ran their full 1-2-3 chain (no hint), records 3 to 10 were cut short (hint).
        var failures = result.FullLog.Split('\n').Where(l => l.Contains("Löschen fehlgeschlagen")).ToList();
        Assert.Equal(10, failures.Count);
        Assert.All(failures.Take(2), l => Assert.DoesNotContain("Wartebudget", l));
        Assert.All(failures.Skip(2), l => Assert.Contains("Wartebudget des Aufräumens von 15 s erschöpft", l));
        // The stored blob (what the worker persists) carries both the first SQL error and the budget hint.
        var json = AssertionResultsJson.Build(result.Results[0]);
        Assert.Contains("Sql Number: 547", json);
        Assert.Contains("Wartebudget", json);
    }

    [Fact]
    public void CleanupWaitBudget_FailureWithinBudget_StoredMessageCarriesNoBudgetHint()
    {
        // One record with a persistent transient conflict: its full 1-2-3 chain (6 s) stays within the
        // budget. It fails, but the budget prevented nothing, so the stored message must not claim it did.
        var svc = new BudgetService();
        var waits = new List<int>();
        var runner = new TestRunner(svc) { Sleep = waits.Add };

        var result = runner.RunAll(new List<TestCase> { ManyRecordsCase("BUDGET07", 1, "contoso_dauerhaft") });

        Assert.Equal(new[] { 1000, 2000, 3000 }, waits);
        var cleanup = Assert.Single(result.Results[0].StepResults, s => s.Action == "Cleanup");
        Assert.Equal("Cleanup: 0 gelöscht, 1 fehlgeschlagen", cleanup.Description);
        Assert.Contains("Sql Number: 547", cleanup.Message);
        Assert.DoesNotContain("Wartebudget", cleanup.Message);
    }

    [Fact]
    public void CleanupWaitBudget_FirstErrorAlreadyCarriesTheHint_HintAppearsOnce()
    {
        // Fifteen records heal after one retry each and use up the budget (reverse order: they are cleaned
        // first). The last record's first failure then gets no retry, so the first error already carries
        // the hint; the stored message must not repeat it.
        var svc = new BudgetService();
        var waits = new List<int>();
        var runner = new TestRunner(svc) { Sleep = waits.Add };

        var steps = new List<TestStep> { new() { StepNumber = 1, Action = "CreateRecord", Entity = "contoso_dauerhaft", Alias = "d" } };
        steps.AddRange(Enumerable.Range(2, 15).Select(i => new TestStep { StepNumber = i, Action = "CreateRecord", Entity = "contoso_einmal", Alias = "e" + i }));
        var result = runner.RunAll(new List<TestCase> { new() { Id = "BUDGET08", Title = "Hinweis nur einmal", Enabled = true, Steps = steps } });

        Assert.Equal(15000, waits.Sum());
        var cleanup = Assert.Single(result.Results[0].StepResults, s => s.Action == "Cleanup");
        Assert.StartsWith("Cleanup: 15 gelöscht, 1 fehlgeschlagen", cleanup.Description);
        var hint = "Wartebudget des Aufräumens von 15 s erschöpft";
        Assert.Equal(1, (cleanup.Message!.Length - cleanup.Message.Replace(hint, "").Length) / hint.Length);
    }

    [Fact]
    public void CleanupWaitBudget_BudgetAbortOnlyInChildPath_StillReachesTheStoredMessage()
    {
        // Cleanup runs in reverse order: the two contoso_dauerhaft records first (full 1-2-3 chains, 12 s,
        // no hint, the first error is the SQL conflict), then the free record whose declared child is
        // being deleted concurrently forever: three child rounds use the last 3 s, the fourth is refused
        // by the budget. Only the child path saw the budget; the stored message must still say so.
        var svc = new BudgetService();
        var waits = new List<int>();
        var runner = new TestRunner(svc) { Sleep = waits.Add };

        var steps = new List<TestStep>
        {
            new() { StepNumber = 1, Action = "CreateRecord", Entity = "contoso_frei", Alias = "frei",
                CleanupChildren = new List<CleanupChildRelation> { new() { Entity = "contoso_kind", LookupField = "contoso_parentid" } } },
            new() { StepNumber = 2, Action = "CreateRecord", Entity = "contoso_dauerhaft", Alias = "d1" },
            new() { StepNumber = 3, Action = "CreateRecord", Entity = "contoso_dauerhaft", Alias = "d2" }
        };
        var result = runner.RunAll(new List<TestCase> { new() { Id = "BUDGET06", Title = "Budget nur im Kindpfad", Enabled = true, Steps = steps } });

        Assert.Equal(new[] { 1000, 2000, 3000, 1000, 2000, 3000, 1000, 1000, 1000 }, waits);
        var cleanup = Assert.Single(result.Results[0].StepResults, s => s.Action == "Cleanup");
        Assert.Equal("Cleanup: 1 gelöscht, 3 fehlgeschlagen", cleanup.Description);
        Assert.Contains("Sql Number: 547", cleanup.Message);
        Assert.Contains("Wartebudget des Aufräumens von 15 s erschöpft", cleanup.Message);
    }

    [Fact]
    public void CleanupWaitBudget_SingleHealedRace_BehavesAsBefore()
    {
        var svc = new BudgetService();
        var waits = new List<int>();
        var runner = new TestRunner(svc) { Sleep = waits.Add };

        var result = runner.RunAll(new List<TestCase> { ManyRecordsCase("BUDGET02", 1, "contoso_einmal") });

        Assert.Equal(new[] { 1000 }, waits);
        Assert.Equal(0, result.CleanupFailedCount);
        var cleanup = Assert.Single(result.Results[0].StepResults, s => s.Action == "Cleanup");
        Assert.Contains("nach Folgeversuch geheilt", cleanup.Description);
    }

    [Fact]
    public void CleanupWaitBudget_ChildRoundsCountAgainstTheSameBudget()
    {
        // Two parents with a declared child relation whose child is being deleted concurrently forever,
        // and whose own delete fails transiently forever. Without the budget: 2 * (10 child rounds + 6) = 32 s.
        var svc = new BudgetService();
        var waits = new List<int>();
        var runner = new TestRunner(svc) { Sleep = waits.Add };

        var steps = Enumerable.Range(1, 2).Select(i => new TestStep
        {
            StepNumber = i, Action = "CreateRecord", Entity = "contoso_dauerhaft", Alias = "p" + i,
            CleanupChildren = new List<CleanupChildRelation>
            {
                new() { Entity = "contoso_kind", LookupField = "contoso_parentid" }
            }
        }).ToList();
        var result = runner.RunAll(new List<TestCase> { new() { Id = "BUDGET03", Title = "Kinder im Budget", Enabled = true, Steps = steps } });

        Assert.True(waits.Sum() <= 15000, $"Wartezeit {waits.Sum()} ms überschreitet das Budget");
        Assert.Contains(result.FullLog.Split('\n'), l => l.Contains("Kind-Löschung fehlgeschlagen") && l.Contains("Wartebudget des Aufräumens von 15 s erschöpft"));
        Assert.True(result.CleanupFailedCount >= 2);
        // The exact wait sequence proves the child rounds really sleep (not only book the budget):
        // parent 1: ten child rounds, then its own retries 1 s and 2 s; parent 2: two child rounds.
        Assert.Equal(Enumerable.Repeat(1000, 10).Concat(new[] { 1000, 2000, 1000, 1000 }), waits);
    }

    [Fact]
    public void CleanupWaitBudget_ChildrenDeletedBeforeAnAbort_StillCountAsDeleted()
    {
        // Each parent has one deletable child and one that is being deleted concurrently forever. Parent 1's
        // relation aborts after ten rounds, parent 2's because the budget is gone. Both deletable children
        // were removed before the abort and must appear in the sum.
        var svc = new BudgetService();
        var waits = new List<int>();
        var runner = new TestRunner(svc) { Sleep = waits.Add };

        var steps = Enumerable.Range(1, 2).Select(i => new TestStep
        {
            StepNumber = i, Action = "CreateRecord", Entity = "contoso_dauerhaft", Alias = "p" + i,
            CleanupChildren = new List<CleanupChildRelation>
            {
                new() { Entity = "contoso_teilkind", LookupField = "contoso_parentid" }
            }
        }).ToList();
        var result = runner.RunAll(new List<TestCase> { new() { Id = "BUDGET05", Title = "Teilerfolg vor Abbruch", Enabled = true, Steps = steps } });

        var cleanup = Assert.Single(result.Results[0].StepResults, s => s.Action == "Cleanup");
        Assert.Equal("Cleanup: 2 gelöscht, 4 fehlgeschlagen", cleanup.Description);
        Assert.Contains(result.FullLog.Split('\n'), l => l.Contains("Kind-Löschung fehlgeschlagen") && l.Contains("vorher 1 Kind(er) gelöscht"));
    }

    [Fact]
    public void CleanupWaitBudget_IsPerTestCase_AndDoesNotTouchTheDeleteRecordStep()
    {
        // Test case 1 exhausts its cleanup budget. Test case 2 deletes a record explicitly whose delete
        // fails three times transiently: the DeleteRecord step still gets its full 1-2-3 chain, and its
        // own cleanup starts with a fresh budget.
        var svc = new BudgetService();
        var waits = new List<int>();
        var runner = new TestRunner(svc) { Sleep = waits.Add };

        var tc2 = new TestCase
        {
            Id = "BUDGET04B", Title = "DeleteRecord nach erschöpftem Budget", Enabled = true,
            Steps = new List<TestStep>
            {
                new() { StepNumber = 1, Action = "CreateRecord", Entity = "contoso_dreimal", Alias = "pos" },
                new() { StepNumber = 2, Action = "DeleteRecord", Alias = "pos" },
                new() { StepNumber = 3, Action = "CreateRecord", Entity = "contoso_einmal", Alias = "rest" }
            }
        };
        var result = runner.RunAll(new List<TestCase> { ManyRecordsCase("BUDGET04A", 10, "contoso_dauerhaft"), tc2 });

        Assert.Equal(15000, waits.Take(waits.Count - 4).Sum());           // case 1: exactly the budget
        Assert.Equal(new[] { 1000, 2000, 3000 }, waits.Skip(waits.Count - 4).Take(3)); // DeleteRecord: full chain
        Assert.Equal(1000, waits.Last());                                  // case 2 cleanup: fresh budget, heals
        var step = Assert.Single(result.Results[1].StepResults, s => s.Action == "DeleteRecord");
        Assert.True(step.Success);
        Assert.Equal(0, result.Results[1].CleanupFailedCount);
    }

    private static TestCase ManyRecordsCase(string id, int count, string entity) => new()
    {
        Id = id,
        Title = "Viele Datensätze mit transientem Konflikt",
        Enabled = true,
        Steps = Enumerable.Range(1, count)
            .Select(i => new TestStep { StepNumber = i, Action = "CreateRecord", Entity = entity, Alias = "r" + i })
            .ToList()
    };

    /// <summary>
    /// Fake whose delete behaviour depends on the entity: contoso_dauerhaft fails transiently forever,
    /// contoso_einmal fails once, contoso_dreimal three times. contoso_kind always has one living child
    /// per parent that is "being deleted concurrently" forever.
    /// </summary>
    private sealed class BudgetService : IOrganizationService
    {
        private readonly Dictionary<Guid, string> _entities = new();
        // contoso_teilkind: per parent one deletable child and one "being deleted concurrently" forever.
        private readonly Dictionary<Guid, List<Guid>> _teilkinder = new();
        private readonly HashSet<Guid> _blockiert = new();
        public readonly Dictionary<Guid, int> Attempts = new();

        public IEnumerable<Guid> Ids(string entity) => _entities.Where(e => e.Value == entity).Select(e => e.Key);

        public Guid Create(Entity entity)
        {
            var id = Guid.NewGuid();
            _entities[id] = entity.LogicalName;
            Attempts[id] = 0;
            return id;
        }

        public void Delete(string entityName, Guid id)
        {
            if (entityName == "contoso_teilkind")
            {
                if (_blockiert.Contains(id))
                    throw new InvalidOperationException(
                        $"More than one concurrent Delete requests detected for an Entity {id} and ObjectTypeCode 11554.");
                foreach (var liste in _teilkinder.Values) liste.Remove(id);
                return;
            }
            if (entityName == "contoso_kind")
                throw new InvalidOperationException(
                    $"More than one concurrent Delete requests detected for an Entity {id} and ObjectTypeCode 11553.");
            Attempts[id] = Attempts.TryGetValue(id, out var n) ? n + 1 : 1;
            var failures = entityName switch
            {
                "contoso_dauerhaft" => int.MaxValue,
                "contoso_einmal" => 1,
                "contoso_dreimal" => 3,
                _ => 0
            };
            if (Attempts[id] <= failures) throw new InvalidOperationException(Sql547);
        }

        public EntityCollection RetrieveMultiple(QueryBase query)
        {
            var result = new EntityCollection();
            if (query is QueryExpression q && q.EntityName == "contoso_kind")
                result.Entities.Add(new Entity("contoso_kind", Guid.NewGuid()));
            if (query is QueryExpression t && t.EntityName == "contoso_teilkind")
            {
                var parent = (Guid)t.Criteria.Conditions[0].Values[0];
                if (!_teilkinder.TryGetValue(parent, out var liste))
                {
                    var blockiert = Guid.NewGuid();
                    _blockiert.Add(blockiert);
                    liste = _teilkinder[parent] = new List<Guid> { Guid.NewGuid(), blockiert };
                }
                foreach (var id in liste) result.Entities.Add(new Entity("contoso_teilkind", id));
            }
            return result;
        }

        public Entity Retrieve(string entityName, Guid id, ColumnSet columnSet) => new Entity(entityName, id);
        public void Update(Entity entity) { }
        public OrganizationResponse Execute(OrganizationRequest request) => new OrganizationResponse();
        public void Associate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) { }
        public void Disassociate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) { }
    }
}
