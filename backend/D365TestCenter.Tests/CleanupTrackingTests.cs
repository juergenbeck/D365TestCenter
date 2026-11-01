using System;
using System.Linq;
using System.Collections.Generic;
using D365TestCenter.Core;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Xunit;

namespace D365TestCenter.Tests;

/// <summary>
/// Pinnt das Cleanup-Tracking-Verhalten des TestRunners durch die ECHTE Wirkung
/// (Regel 11 / Test prüft echte Änderung): ein per CreateRecord ERZEUGTER Record
/// landet in der Cleanup-Löschliste und wird bei KeepRecords=false gelöscht; ein
/// per FindRecord/WaitForRecord nur GEFUNDENER Bestands-Record NICHT.
///
/// Regression zum Fix (StepWaitForRecord ruft RegisterRecord mit
/// trackForCleanup:false): der ModelsJsonTests-Unit-Test deckt nur die
/// RegisterRecord-Mechanik ab, NICHT die Verdrahtung im Ausführungspfad. Würde
/// jemand das trackForCleanup:false in StepWaitForRecord wieder entfernen, bliebe
/// jener Unit-Test grün - dieser Integrationstest würde rot. Belegt wird die Wirkung
/// über echte Delete-Aufrufe am Service, nicht über Log- oder Aufruf-Präsenz.
/// </summary>
public class CleanupTrackingTests
{
    [Fact]
    public void Cleanup_DeletesCreatedRecord_ButLeavesFoundRecord()
    {
        var svc = new CleanupTrackingService();
        var runner = new TestRunner(svc); // KeepRecords default false -> Cleanup aktiv

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "CLEAN01",
                Title = "CreateRecord + FindRecord, danach Cleanup",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new() { StepNumber = 1, Action = "CreateRecord", Entity = "accounts", Alias = "created" },
                    new()
                    {
                        StepNumber = 2, Action = "FindRecord", Entity = "accounts", Alias = "wbcfg",
                        PollingIntervalMs = 1, TimeoutSeconds = 10,
                        Filter = new List<FilterCondition>
                        {
                            new() { Field = "name", Operator = "Equals", Value = "Shared Master Data" }
                        }
                    }
                }
            }
        });

        // Beide Steps liefen fehlerfrei (FindRecord hat den Bestands-Record gefunden).
        Assert.Equal(0, result.ErrorCount);
        Assert.Single(svc.CreatedIds);
        var createdId = svc.CreatedIds[0];

        // Cleanup ist aktiv (KeepRecords=false): der ERZEUGTE Record wird gelöscht ...
        Assert.Contains(createdId, svc.DeletedIds);
        // ... der per FindRecord GEFUNDENE Bestands-Record NICHT (der eigentliche Fix).
        Assert.DoesNotContain(svc.FoundRecordId, svc.DeletedIds);
        // Genau einer gelöscht: nur der erzeugte, nicht der gefundene.
        Assert.Single(svc.DeletedIds);
    }

    [Fact]
    public void FindRecord_FoundRecord_IsNotRegisteredForCleanup()
    {
        var svc = new CleanupTrackingService();
        var runner = new TestRunner(svc); // KeepRecords default false -> Cleanup aktiv

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "CLEAN02",
                Title = "Nur FindRecord (reiner Lesezugriff)",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new()
                    {
                        StepNumber = 1, Action = "FindRecord", Entity = "accounts", Alias = "wbcfg",
                        PollingIntervalMs = 1, TimeoutSeconds = 10,
                        Filter = new List<FilterCondition>
                        {
                            new() { Field = "name", Operator = "Equals", Value = "Shared Master Data" }
                        }
                    }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        Assert.True(svc.RetrieveMultipleCalls > 0); // FindRecord hat wirklich abgefragt
        // Nur GEFUNDEN, nichts erzeugt -> der Cleanup darf NICHTS löschen.
        Assert.Empty(svc.DeletedIds);
    }

    // ════════════════════════════════════════════════════════════════
    //  FB-54: serverseitig erzeugte Records tracken (trackForCleanup /
    //  TrackRecord) + Cleanup-Fehler-Sichtbarkeit
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void WaitForRecord_WithTrackForCleanup_DeletesFoundServerSideRecord()
    {
        var svc = new CleanupTrackingService();
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "FB54-A1",
                Title = "trackForCleanup:true nimmt den gefundenen Record in die Löschliste",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    // Simuliert den von der getesteten API SERVERSEITIG erzeugten Record
                    // (z.B. invoice), den der Test anschließend findet und markiert.
                    new()
                    {
                        StepNumber = 1, Action = "WaitForRecord", Entity = "accounts", Alias = "beleg",
                        TrackForCleanup = true,
                        PollingIntervalMs = 1, TimeoutSeconds = 10,
                        Filter = new List<FilterCondition>
                        {
                            new() { Field = "name", Operator = "Equals", Value = "Server-Side Created" }
                        }
                    }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        // Der GEFUNDENE Record wird jetzt gelöscht — das explizite Flag hebt den
        // Stammdaten-Schutz-Default gezielt auf (Gegenprobe: CLEAN01/CLEAN02 oben
        // pinnen weiter das Default-false-Verhalten).
        Assert.Contains(svc.FoundRecordId, svc.DeletedIds);
        Assert.Single(svc.DeletedIds);
    }

    [Fact]
    public void TrackRecord_KnownId_IsDeletedInCleanup()
    {
        var svc = new CleanupTrackingService();
        var runner = new TestRunner(svc);
        var serverSideId = Guid.NewGuid(); // simuliert eine Custom-API-Output-Id

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "FB54-A2",
                Title = "TrackRecord registriert eine bekannte Id für den Cleanup",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new()
                    {
                        StepNumber = 1, Action = "TrackRecord", Entity = "invoices",
                        Alias = "inv", RecordId = serverSideId.ToString()
                    }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        Assert.Contains(serverSideId, svc.DeletedIds);
        Assert.Single(svc.DeletedIds);
    }

    [Fact]
    public void TrackRecord_PlaceholderResolved_AndAlreadyTrackedRecordIsNotDeletedTwice()
    {
        var svc = new CleanupTrackingService();
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "FB54-A2b",
                Title = "TrackRecord löst Platzhalter auf; Dedup verhindert Doppel-Delete",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new() { StepNumber = 1, Action = "CreateRecord", Entity = "accounts", Alias = "created" },
                    // Referenziert den schon getrackten Record per Platzhalter — der
                    // Dedup in RegisterRecord verhindert den zweiten (404-)Delete.
                    new()
                    {
                        StepNumber = 2, Action = "TrackRecord", Entity = "accounts",
                        Alias = "same", RecordId = "{created.id}"
                    }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        var createdId = Assert.Single(svc.CreatedIds);
        Assert.Equal(createdId, Assert.Single(svc.DeletedIds));
        Assert.Equal(0, result.CleanupFailedCount);
    }

    [Fact]
    public void TrackRecord_UnresolvedPlaceholder_IsError_NotSilentlyIgnored()
    {
        var svc = new CleanupTrackingService();
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "FB54-A2c",
                Title = "TrackRecord mit unauflösbarem Platzhalter bricht als Error ab",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new()
                    {
                        StepNumber = 1, Action = "TrackRecord", Entity = "invoices",
                        RecordId = "{missing.outputs.InvoiceId}"
                    }
                }
            }
        });

        Assert.Equal(1, result.ErrorCount);
        Assert.Empty(svc.DeletedIds);
    }

    [Fact]
    public void CleanupFailure_IsCountedOnRun_ButOutcomeStaysGreen()
    {
        var svc = new CleanupTrackingService();
        svc.FailDeleteFor.Add("account"); // simuliert restrict-delete-Blocker (FB-54)
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "FB54-C",
                Title = "Delete-Blocker: Test bleibt grün, der Lauf weist den Cleanup-Fehler aus",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new() { StepNumber = 1, Action = "CreateRecord", Entity = "accounts", Alias = "acc" },
                    new() { StepNumber = 2, Action = "CreateRecord", Entity = "contacts", Alias = "con" }
                }
            }
        });

        // Outcome bewusst unberührt: fachlich ist der Test grün.
        Assert.Equal(1, result.PassedCount);
        Assert.Equal(0, result.ErrorCount);
        // Aber der Lauf macht das Datenleck sichtbar (FB-54 Sichtbarkeits-Lücke).
        Assert.Equal(1, result.CleanupFailedCount);
        Assert.Equal(1, result.Results[0].CleanupFailedCount);
        // Der Contact wurde geräumt, der blockierte Account nicht.
        Assert.Single(svc.DeletedIds);
        var cleanupStep = Assert.Single(
            result.Results[0].StepResults,
            s => string.Equals(s.Action, "Cleanup", StringComparison.OrdinalIgnoreCase));
        Assert.False(cleanupStep.Success);
        Assert.Contains("account", cleanupStep.Message);
    }

    // ════════════════════════════════════════════════════════════════
    //  ADR-2026-07-23-0808: deklarative Cleanup-Kind-Beziehungen
    //  (cleanupChildren) + 404-Toleranz im Cleanup
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void CleanupChildren_DeletesDeclaredChildrenBeforeParent()
    {
        var svc = new RestrictCleanupService();
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "CHILD01",
                Title = "cleanupChildren räumt Restrict-Kinder vor dem Parent",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    // Simuliert die Test-Auftragsposition, an der ein Plugin asynchron Monatszeilen
                    // (Restrict-Delete-Kinder) erzeugt hat: ohne die Deklaration
                    // scheitert der Cleanup-Delete des Parents dauerhaft.
                    new()
                    {
                        StepNumber = 1, Action = "CreateRecord", Entity = "contoso_bestellung", Alias = "pos",
                        CleanupChildren = new List<CleanupChildRelation>
                        {
                            new() { Entity = "contoso_umsatzplan", LookupField = "contoso_bestellungid" }
                        }
                    }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        // Beide plugin-erzeugten Kinder wurden zur Cleanup-Zeit gefunden und gelöscht ...
        Assert.Equal(2, svc.DeletedChildIds.Count);
        // ... VOR dem Parent (sonst hätte dessen Restrict-Simulation geworfen):
        Assert.True(svc.ParentDeleted);
        Assert.Equal(0, result.CleanupFailedCount);

        // Die Summenzeile zählt die Kind-Deletes MIT (2 Kinder + 1 Parent = 3) —
        // Kind-FEHLER erhöhen 'failed', also müssen Kind-Erfolge 'deleted' erhöhen,
        // sonst widerspricht die Steps-Tab-Zeile dem Detail-Log ("Cleanup-Kinder:
        // 2x ... gelöscht") direkt darüber (Handbuch Kap. 12, Log-Sichtbarkeit).
        var cleanupStep = Assert.Single(
            result.Results[0].StepResults,
            s => string.Equals(s.Action, "Cleanup", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Cleanup: 3 gelöscht, 0 fehlgeschlagen", cleanupStep.Description);
    }

    [Fact]
    public void CleanupChildren_WithoutDeclaration_ParentDeleteStillFails()
    {
        // Gegenprobe: ohne Deklaration bleibt das heutige Verhalten (Restrict-Blocker
        // wird als Cleanup-Fehler gezählt, die Kinder bleiben liegen).
        var svc = new RestrictCleanupService();
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "CHILD02",
                Title = "Ohne cleanupChildren blockt der Restrict-Delete weiter",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new() { StepNumber = 1, Action = "CreateRecord", Entity = "contoso_bestellung", Alias = "pos" }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        Assert.Empty(svc.DeletedChildIds);
        Assert.False(svc.ParentDeleted);
        Assert.Equal(1, result.CleanupFailedCount);
    }

    [Fact]
    public void CleanupChildren_ConcurrentDeleteConflict_ReconcilesInFollowUpRound()
    {
        // Live belegt (DEV-Org): der async Abbau-Job eines Parent-Deletes löscht
        // dieselben contoso_umsatzplan-Kinder parallel -> "More than one concurrent Delete
        // requests detected". Der Cleanup wertet das nicht als Fehler, sondern prüft
        // in einer Folgerunde nach (Query leer = Ziel erreicht).
        var svc = new RestrictCleanupService { ConflictOnFirstChildDelete = true };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "CHILD04",
                Title = "Konkurrierender Kind-Delete wird in Folgerunde rekonziliert",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new()
                    {
                        StepNumber = 1, Action = "CreateRecord", Entity = "contoso_bestellung", Alias = "pos",
                        CleanupChildren = new List<CleanupChildRelation>
                        {
                            new() { Entity = "contoso_umsatzplan", LookupField = "contoso_bestellungid" }
                        }
                    }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(0, result.CleanupFailedCount);
        // Kind 1 hat der "parallele Job" gelöscht (Konflikt), Kind 2 wir selbst:
        Assert.Single(svc.DeletedChildIds);
        Assert.True(svc.ParentDeleted);
    }

    [Fact]
    public void CleanupDelete_ObjectDoesNotExist_CountsAsAlreadyCleaned()
    {
        // Ein getrackter Record, den die Plattform-Cascade beim Delete eines
        // Eltern-Records bereits mitgenommen hat, wirft 404/ObjectDoesNotExist —
        // das ist kein Datenleck und darf die CLEANUP-WARNUNG nicht mehr erhöhen.
        var svc = new RestrictCleanupService { ThrowNotExistOnParentDelete = true };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "CHILD03",
                Title = "404 beim Cleanup-Delete zählt als bereits geräumt",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new() { StepNumber = 1, Action = "CreateRecord", Entity = "contoso_bestellung", Alias = "pos" }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(0, result.CleanupFailedCount);
        Assert.False(svc.ParentDeleted); // der Delete kam nie durch — er warf 404
    }

    [Fact]
    public void CleanupDelete_TransientForeignKeyConflict_SucceedsOnFollowUpAttempt()
    {
        // ADR-2026-09-20-1547, live auf einer Kundenumgebung belegt: ein async Fremd-Plugin legt im
        // Rennen einen abhängigen Record an, der Delete scheitert an dessen Fremdschlüssel
        // (SQL 547). Beim Folgeversuch besteht das Rennen nicht mehr und der Delete gelingt.
        var svc = new TransientDeleteService { FailuresBeforeSuccess = 1, Message = Sql547 };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientCase("RETRY01") });

        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(0, result.CleanupFailedCount);
        Assert.True(svc.Deleted);
        Assert.Equal(2, svc.DeleteAttempts);   // ein Fehlschlag, dann Erfolg

        // Kriterium aus ADR-2026-09-20-1547: der geheilte Fall muss sichtbar sein, und zwar
        // NEBEN dem Log, weil jbe_fulllog im Worker-Modell leer bleibt (FB-55). Er landet
        // deshalb als Cleanup-Eintrag mit passed=true im jbe_assertionresults-Blob.
        var tc = result.Results.Single();
        var cleanup = tc.StepResults.Single(x => x.Action == "Cleanup");
        Assert.Contains("nach Folgeversuch geheilt", cleanup.Description);
        Assert.Contains("transienter Konflikt", cleanup.Message);
        var blob = AssertionResultsJson.Build(tc);
        Assert.Contains("\"action\":\"Cleanup\"", blob);
        Assert.Contains("nach Folgeversuch geheilt", blob);
    }

    [Fact]
    public void CleanupDelete_TransientConflictThatNeverClears_FailsAfterThreeFollowUps()
    {
        // Bleibt der Konflikt bestehen, gibt der Cleanup nach den Folgeversuchen auf und
        // zählt den Record als Fehlschlag. Die CLEANUP-WARNUNG bleibt damit ein echter
        // Rest-Indikator und wird nicht durch die Wiederholung verschluckt.
        var svc = new TransientDeleteService { FailuresBeforeSuccess = int.MaxValue, Message = Sql547 };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientCase("RETRY02") });

        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(1, result.CleanupFailedCount);
        Assert.False(svc.Deleted);
        Assert.Equal(4, svc.DeleteAttempts);   // Erstversuch plus drei Folgeversuche
    }

    [Fact]
    public void CleanupDelete_NonTransientError_FailsImmediatelyWithoutRetry()
    {
        // Der wichtigste der drei Fälle: ein Fehler, der NICHT zur transienten Klasse gehört,
        // darf keinen einzigen Folgeversuch bekommen. Ein zu weites Muster würde jeden echten,
        // dauerhaften Delete-Fehler dreimal wiederholen und ihn verdecken, falls er einmal
        // zufällig durchgeht.
        var svc = new TransientDeleteService
        {
            FailuresBeforeSuccess = int.MaxValue,
            Message = "The user does not have permission to delete the record."
        };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientCase("RETRY03") });

        Assert.Equal(1, result.CleanupFailedCount);
        Assert.False(svc.Deleted);
        Assert.Equal(1, svc.DeleteAttempts);   // genau ein Versuch, keine Wiederholung
    }

    [Fact]
    public void CleanupDelete_MessageContainingTheDigits547_IsNotTreatedAsTransient()
    {
        // Grauzone, die der reine Berechtigungsfall NICHT bindet: Dataverse nennt in seinen
        // Fault-Texten regelmäßig die Datensatz-Id, und eine GUID enthält irgendwann die
        // Ziffernfolge 547. Ein Muster, das nur auf "547" prüft, würde jeden solchen Fehler
        // dreimal wiederholen und ihn dabei verdecken. Nur die volle Wendung "Sql Number: 547"
        // zählt.
        var svc = new TransientDeleteService
        {
            FailuresBeforeSuccess = int.MaxValue,
            Message = "account 0e547a31-1f2b-4c9d-8a10-547bc0de1234: The record is read-only and cannot be deleted."
        };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientCase("RETRY04") });

        Assert.Equal(1, result.CleanupFailedCount);
        Assert.Equal(1, svc.DeleteAttempts);
    }

    [Fact]
    public void CleanupDelete_PermanentRestrictConflict_IsNotTreatedAsTransient()
    {
        // Zweite Grauzone: das Wort "conflict" allein darf nicht reichen. Ein dauerhafter
        // Restrict-Fremdschlüssel formuliert sich fast wie der transiente Fall, ist aber
        // durch keine Wiederholung zu heilen; er trägt weder "Sql Number: 547" noch den
        // Dataverse-Text "concurrent Delete request".
        var svc = new TransientDeleteService
        {
            FailuresBeforeSuccess = int.MaxValue,
            Message = "The delete conflicted with a Restrict relationship: the record is referenced by another entity and cannot be deleted."
        };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientCase("RETRY05") });

        Assert.Equal(1, result.CleanupFailedCount);
        Assert.Equal(1, svc.DeleteAttempts);
    }

    private const string Sql547 =
        "Sql error: Statement conflicted with a constraint. The DELETE statement conflicted with the " +
        "REFERENCE constraint \"contoso_score_accountid_account\". CRM ErrorCode: -2147185375 Sql Number: 547";

    // ADR-2026-11-01-2112: Der explizite DeleteRecord-Schritt räumt deklarierte Kinder und wiederholt
    // transiente Konflikte wie das Abschlussaufräumen. Vorher löschte er genau einmal, ohne beides; ein
    // Angebot mit asynchron entstandenen Pipeline-Zeilen ließ den Schritt und damit den Fall scheitern.

    [Fact]
    public void DeleteRecordStep_DeletesDeclaredChildrenBeforeParent()
    {
        var svc = new RestrictCleanupService();
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase>
        {
            new()
            {
                Id = "STEPCHILD01",
                Title = "DeleteRecord räumt die deklarierten Kinder vor dem Parent",
                Enabled = true,
                Steps = new List<TestStep>
                {
                    new()
                    {
                        StepNumber = 1, Action = "CreateRecord", Entity = "contoso_bestellung", Alias = "pos",
                        CleanupChildren = new List<CleanupChildRelation>
                        {
                            new() { Entity = "contoso_umsatzplan", LookupField = "contoso_bestellungid" }
                        }
                    },
                    new() { StepNumber = 2, Action = "DeleteRecord", Alias = "pos" }
                }
            }
        });

        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(0, result.FailedCount);
        Assert.Equal(2, svc.DeletedChildIds.Count);
        Assert.True(svc.ParentDeleted);
        var schritt = Assert.Single(result.Results[0].StepResults, s => s.Action == "DeleteRecord");
        Assert.True(schritt.Success);
    }

    [Fact]
    public void DeleteRecordStep_TransientConflict_SucceedsOnFollowUpAttempt()
    {
        var svc = new TransientDeleteService { FailuresBeforeSuccess = 1, Message = Sql547 };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientStepCase("STEPRETRY01") });

        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(0, result.FailedCount);
        Assert.True(svc.Deleted);
        var schritt = Assert.Single(result.Results[0].StepResults, s => s.Action == "DeleteRecord");
        Assert.True(schritt.Success);
    }

    [Fact]
    public void DeleteRecordStep_NonTransientError_FailsWithoutFollowUp()
    {
        // Wächter gegen ein zu weites Muster: ein dauerhafter Fehler darf im Schritt nicht wiederholt
        // werden. Der Schritt scheitert beim ersten Versuch; der zweite Versuch ist der des
        // Abschlussaufräumens, das ebenfalls nicht wiederholt.
        var svc = new TransientDeleteService
        {
            FailuresBeforeSuccess = int.MaxValue,
            Message = "Principal user is missing prvDeletecontoso_bestellung privilege."
        };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientStepCase("STEPRETRY02") });

        Assert.Equal(1, result.ErrorCount + result.FailedCount);
        Assert.Equal(2, svc.DeleteAttempts);
        Assert.False(svc.Deleted);
    }

    // Nachtrag ADR-2026-11-01-2112: „There is no active transaction“ beim Löschen eines Kopfes, dessen
    // Positionen der Fall gerade gelöscht hat (asynchrone Ketten am Kopf), heilte auf einer Kunden-DEV-Umgebung in sechs von
    // sechs Fällen im Abschlussaufräumen wenige Sekunden später.
    private const string NoActiveTransaction =
        "There is no active transaction. This error is usually caused by custom plug-ins that ignore errors " +
        "from service calls and continue processing.";

    [Fact]
    public void DeleteRecordStep_NoActiveTransaction_SucceedsOnFollowUpAttempt()
    {
        var svc = new TransientDeleteService { FailuresBeforeSuccess = 1, Message = NoActiveTransaction };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientStepCase("STEPTRX01") });

        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(0, result.FailedCount);
        Assert.True(svc.Deleted);
    }

    [Fact]
    public void CleanupDelete_NoActiveTransaction_SucceedsOnFollowUpAttempt()
    {
        var svc = new TransientDeleteService { FailuresBeforeSuccess = 1, Message = NoActiveTransaction };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientCase("TRX01") });

        Assert.Equal(0, result.CleanupFailedCount);
        Assert.True(svc.Deleted);
        Assert.Equal(2, svc.DeleteAttempts);
    }

    [Fact]
    public void CleanupDelete_OtherTransactionMessage_IsNotTreatedAsTransient()
    {
        // Grauzone: das Wort „transaction“ allein ist kein Merkmal; erkannt wird nur der ganze Satz.
        var svc = new TransientDeleteService
        {
            FailuresBeforeSuccess = int.MaxValue,
            Message = "The transaction log for database 'org' is full due to 'LOG_BACKUP'."
        };
        var runner = new TestRunner(svc);

        var result = runner.RunAll(new List<TestCase> { TransientCase("TRX02") });

        Assert.Equal(1, result.CleanupFailedCount);
        Assert.Equal(1, svc.DeleteAttempts);
    }

    private static TestCase TransientStepCase(string id) => new()
    {
        Id = id,
        Title = "Expliziter DeleteRecord mit transientem Konflikt",
        Enabled = true,
        Steps = new List<TestStep>
        {
            new() { StepNumber = 1, Action = "CreateRecord", Entity = "contoso_bestellung", Alias = "pos" },
            new() { StepNumber = 2, Action = "DeleteRecord", Alias = "pos" }
        }
    };

    private static TestCase TransientCase(string id) => new()
    {
        Id = id,
        Title = "Parent-Delete mit transientem Konflikt",
        Enabled = true,
        Steps = new List<TestStep>
        {
            new() { StepNumber = 1, Action = "CreateRecord", Entity = "contoso_bestellung", Alias = "pos" }
        }
    };

    /// <summary>
    /// Fake für die Parent-Delete-Folgeversuche (ADR-2026-09-20-1547): Delete wirft die
    /// eingestellte Meldung, bis <see cref="FailuresBeforeSuccess"/> Versuche verbraucht sind,
    /// und zählt dabei jeden Versuch mit. Damit ist sowohl das Heilen als auch das Ausbleiben
    /// jeder Wiederholung prüfbar.
    /// </summary>
    private sealed class TransientDeleteService : IOrganizationService
    {
        public int FailuresBeforeSuccess { get; set; }
        public string Message { get; set; } = "";
        public int DeleteAttempts { get; private set; }
        public bool Deleted { get; private set; }

        public Guid Create(Entity entity) => Guid.NewGuid();

        public void Delete(string entityName, Guid id)
        {
            DeleteAttempts++;
            if (DeleteAttempts <= FailuresBeforeSuccess)
                throw new InvalidOperationException(Message);
            Deleted = true;
        }

        public EntityCollection RetrieveMultiple(QueryBase query) => new EntityCollection();
        public Entity Retrieve(string entityName, Guid id, ColumnSet columnSet) => new Entity(entityName, id);
        public void Update(Entity entity) { }
        public OrganizationResponse Execute(OrganizationRequest request) => new OrganizationResponse();
        public void Associate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) { }
        public void Disassociate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) { }
    }

    /// <summary>
    /// Fake für die cleanupChildren-Wirkungstests: Create legt den Parent an, an dem
    /// zwei "plugin-erzeugte" Kinder (contoso_umsatzplan) hängen. RetrieveMultiple auf die
    /// Kind-Entität liefert die noch lebenden Kinder; Delete des Parents wirft, solange
    /// Kinder leben (Restrict-Simulation), bzw. optional 404/ObjectDoesNotExist.
    /// </summary>
    private sealed class RestrictCleanupService : IOrganizationService
    {
        public Guid ParentId { get; private set; }
        public readonly List<Guid> LivingChildIds = new();
        public readonly List<Guid> DeletedChildIds = new();
        public bool ParentDeleted { get; private set; }
        public bool ThrowNotExistOnParentDelete { get; set; }
        public bool ConflictOnFirstChildDelete { get; set; }

        public Guid Create(Entity entity)
        {
            ParentId = Guid.NewGuid();
            LivingChildIds.Add(Guid.NewGuid());
            LivingChildIds.Add(Guid.NewGuid());
            return ParentId;
        }

        public void Delete(string entityName, Guid id)
        {
            if (entityName == "contoso_umsatzplan")
            {
                if (ConflictOnFirstChildDelete)
                {
                    // Simuliert den parallelen async-Job: ER löscht das Kind (es lebt
                    // nicht mehr), unser Delete-Versuch scheitert am Plattform-Konflikt.
                    ConflictOnFirstChildDelete = false;
                    LivingChildIds.Remove(id);
                    throw new InvalidOperationException(
                        $"More than one concurrent Delete requests detected for an Entity {id} and ObjectTypeCode 11553.");
                }
                LivingChildIds.Remove(id);
                DeletedChildIds.Add(id);
                return;
            }
            if (ThrowNotExistOnParentDelete)
            {
                var fault = new Microsoft.Xrm.Sdk.OrganizationServiceFault
                {
                    ErrorCode = unchecked((int)0x80040217),
                    Message = $"{entityName} With Id = {id} Does Not Exist"
                };
                throw new System.ServiceModel.FaultException<Microsoft.Xrm.Sdk.OrganizationServiceFault>(
                    fault, new System.ServiceModel.FaultReason(fault.Message));
            }
            if (LivingChildIds.Count > 0)
                throw new InvalidOperationException(
                    "The object you tried to delete is associated with another object and cannot be deleted.");
            ParentDeleted = true;
        }

        public EntityCollection RetrieveMultiple(QueryBase query)
        {
            var ec = new EntityCollection();
            if (query is QueryExpression qe && qe.EntityName == "contoso_umsatzplan")
                foreach (var childId in LivingChildIds)
                    ec.Entities.Add(new Entity("contoso_umsatzplan", childId));
            return ec;
        }

        public Entity Retrieve(string entityName, Guid id, ColumnSet columnSet) => new Entity(entityName, id);
        public void Update(Entity entity) { }
        public OrganizationResponse Execute(OrganizationRequest request) => new OrganizationResponse();
        public void Associate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) { }
        public void Disassociate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) { }
    }

    /// <summary>
    /// Minimaler IOrganizationService-Fake mit Wirkungs-Tracking: Create vergibt eine
    /// Id und merkt sie, Delete merkt die gelöschte Id, RetrieveMultiple liefert für
    /// die Stammdaten-Entity genau einen festen Bestands-Record (FindRecord-Treffer).
    /// Diagnostik-Queries auf andere Entities (z.B. plugintracelog) bleiben leer.
    /// FB-54: Delete wirft für Entities in FailDeleteFor (Restrict-Delete-Simulation).
    /// </summary>
    private sealed class CleanupTrackingService : IOrganizationService
    {
        public readonly Guid FoundRecordId = Guid.NewGuid();
        public readonly List<Guid> CreatedIds = new();
        public readonly List<Guid> DeletedIds = new();
        public readonly HashSet<string> FailDeleteFor = new(StringComparer.OrdinalIgnoreCase);
        public int RetrieveMultipleCalls;
        private const string FoundEntityName = "account";

        public Guid Create(Entity entity)
        {
            var id = Guid.NewGuid();
            CreatedIds.Add(id);
            return id;
        }

        public void Delete(string entityName, Guid id)
        {
            if (FailDeleteFor.Contains(entityName))
                throw new InvalidOperationException(
                    $"The {entityName} record cannot be deleted because it is associated with dependents.");
            DeletedIds.Add(id);
        }

        public EntityCollection RetrieveMultiple(QueryBase query)
        {
            RetrieveMultipleCalls++;
            var ec = new EntityCollection();
            if ((query as QueryExpression)?.EntityName == FoundEntityName)
                ec.Entities.Add(new Entity(FoundEntityName, FoundRecordId));
            return ec;
        }

        public Entity Retrieve(string entityName, Guid id, ColumnSet columnSet) => new Entity(entityName, id);
        public void Update(Entity entity) { }
        public OrganizationResponse Execute(OrganizationRequest request) => new OrganizationResponse();
        public void Associate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) { }
        public void Disassociate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities) { }
    }
}
