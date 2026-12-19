using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Xrm.Sdk;
using Newtonsoft.Json.Linq;

namespace D365TestCenter.Core;

/// <summary>
/// Zentrale Platzhalter-Engine. Ersetzt Platzhalter in Strings und Dictionaries.
/// Generierte Werte werden pro Testfall gespeichert und wiederverwendet.
/// </summary>
public sealed class PlaceholderEngine
{
    private static readonly Regex GeneratedPattern = new(@"\{GENERATED:(\w+)\}", RegexOptions.Compiled);
    private static readonly Regex RecordPattern = new(@"\{RECORD:(\w+)\}", RegexOptions.Compiled);
    private static readonly Regex ResultPattern = new(@"\{RESULT:(\w+)\.(\w+)\}", RegexOptions.Compiled);
    private static readonly Regex AliasIdPattern = new(@"\{(\w+)\.id\}", RegexOptions.Compiled);
    private static readonly Regex AliasFieldPattern = new(@"\{(\w+)\.fields\.(\w+)\}", RegexOptions.Compiled);
    private static readonly Regex RowPattern = new(@"\{ROW:(\w+)\}", RegexOptions.Compiled);
    // A4: ExecuteRequest-Output via outputAlias. Mit optionalem [type=...]-Filter
    // für EntityReferenceCollection.
    private static readonly Regex OutputAliasPattern = new(
        @"\{(\w+)\.outputs\.(\w+)(?:\[type=(\w+)\])?\}", RegexOptions.Compiled);

    // ADR-2026-12-02-1903: general relative time stamp, e.g. {TIMESTAMP_MINUS_3D}.
    private static readonly Regex RelativeTimestampPattern = new(
        @"\{TIMESTAMP_(MINUS|PLUS)_([0-9]{1,4})([MHD])\}", RegexOptions.Compiled);

    /// <summary>
    /// Fixed-name placeholders that <see cref="Resolve"/> replaces literally. {CONTACT_ID} and
    /// {ACCOUNT_ID} resolve only once a record of that type is registered, but are valid names.
    /// </summary>
    public static readonly IReadOnlyCollection<string> StaticPlaceholderNames = new[]
    {
        "TESTID", "PREFIX", "TIMESTAMP", "TIMESTAMP_COMPACT", "TIMESTAMP_ISO",
        "GUID", "NOW_UTC", "NOW_MINUS_1H", "CONTACT_ID", "ACCOUNT_ID",
        "ORG_URL", "CURRENT_USER_ID",
    };

    private static readonly HashSet<string> StaticPlaceholderSet =
        new(StaticPlaceholderNames, StringComparer.Ordinal);

    /// <summary>
    /// True when <paramref name="token"/> (a full token including the braces, e.g.
    /// "{TIMESTAMP_MINUS_3D}") has a shape that <see cref="Resolve"/> knows how to resolve.
    /// Says nothing about whether a referenced alias or data-row column exists at runtime
    /// (that is ALIAS_UNDEFINED's job). Single source for the pack validator's
    /// PLACEHOLDER_UNKNOWN rule, so the validator cannot drift from the engine
    /// (ADR-2026-12-02-1903).
    /// </summary>
    public static bool IsKnownPlaceholder(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length < 3 || token[0] != '{' || token[token.Length - 1] != '}')
            return false;
        if (StaticPlaceholderSet.Contains(token.Substring(1, token.Length - 2)))
            return true;
        return IsFullMatch(RelativeTimestampPattern, token)
            || IsFullMatch(GeneratedPattern, token)
            || IsFullMatch(RecordPattern, token)
            || IsFullMatch(ResultPattern, token)
            || IsFullMatch(RowPattern, token)
            || IsFullMatch(OutputAliasPattern, token)
            || IsFullMatch(AliasFieldPattern, token)
            || IsFullMatch(AliasIdPattern, token);
    }

    // Placeholder shape, the same as the pack validator's PLACEHOLDER_UNKNOWN token: a name
    // that starts with a letter or underscore, optional '.'/':' segments, optional [type=x].
    private static readonly Regex PlaceholderShapePattern = new(
        @"\{[A-Za-z_]\w*(?:[.:]\w*)*(?:\[type=\w+\])?\}", RegexOptions.Compiled);

    /// <summary>
    /// Placeholder tokens left in an already resolved string. With
    /// <paramref name="knownShapesOnly"/> false every placeholder-shaped token counts (a
    /// typo such as '{TIMESTMAP}' as well as an unknown alias in '{rec.id}'); with true only
    /// tokens <see cref="IsKnownPlaceholder"/> accepts and not preceded by '$', for JavaScript
    /// where '({x})' is code and '${el.id}' is a template literal.
    /// Used where a literal placeholder would silently test something else (BrowserAction).
    /// </summary>
    public static IReadOnlyList<string> FindUnresolvedTokens(string? resolved, bool knownShapesOnly)
    {
        if (string.IsNullOrEmpty(resolved)) return Array.Empty<string>();
        return PlaceholderShapePattern.Matches(resolved!).Cast<Match>()
            .Where(m => !knownShapesOnly || (IsKnownPlaceholder(m.Value) && (m.Index == 0 || resolved![m.Index - 1] != '$')))
            .Select(m => m.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsFullMatch(Regex pattern, string token)
    {
        var m = pattern.Match(token);
        return m.Success && m.Index == 0 && m.Length == token.Length;
    }

    private static DateTime ApplyOffset(DateTime now, string direction, int amount, string unit)
    {
        var signed = direction == "MINUS" ? -amount : amount;
        return unit switch
        {
            "M" => now.AddMinutes(signed),
            "H" => now.AddHours(signed),
            _ => now.AddDays(signed),
        };
    }

    private readonly Bogus.Faker _faker = new Bogus.Faker("de");

    /// <summary>
    /// Löst alle Platzhalter in einem Template-String auf.
    /// </summary>
    public string Resolve(string template, TestContext ctx)
    {
        if (string.IsNullOrEmpty(template))
            return template;

        var result = template;

        // Statische Platzhalter
        var now = DateTime.UtcNow;
        result = result
            .Replace("{TESTID}", ctx.TestId)
            .Replace("{PREFIX}", "ITT")
            .Replace("{TIMESTAMP}", now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture))
            .Replace("{TIMESTAMP_COMPACT}", now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture))
            .Replace("{TIMESTAMP_ISO}", now.ToString("O"))
            .Replace("{GUID}", Guid.NewGuid().ToString("N").Substring(0, 8))
            .Replace("{NOW_UTC}", now.ToString("O"))
            .Replace("{NOW_MINUS_1H}", now.AddHours(-1).ToString("O"));

        // {ORG_URL}: organization URL of the connection, no trailing slash, so a pack writes
        // "{ORG_URL}/main.aspx?...". {CURRENT_USER_ID}: id of the signed-in user (WhoAmI),
        // fetched only when the token occurs. Missing value -> error, never a literal.
        if (result.Contains("{ORG_URL}"))
        {
            if (string.IsNullOrWhiteSpace(ctx.OrganizationUrl))
                throw new InvalidOperationException(
                    "Platzhalter '{ORG_URL}': Die Organisationsadresse ist in diesem Ausführungspfad nicht bekannt " +
                    "(nur der CLI-Pfad setzt sie aus --org).");
            result = result.Replace("{ORG_URL}", ctx.OrganizationUrl!.Trim().TrimEnd('/'));
        }
        if (result.Contains("{CURRENT_USER_ID}"))
        {
            if (ctx.CurrentUserIdProvider == null)
                throw new InvalidOperationException(
                    "Platzhalter '{CURRENT_USER_ID}': Kein WhoAmI-Zugang in diesem Kontext.");
            result = result.Replace("{CURRENT_USER_ID}", ctx.CurrentUserIdProvider().ToString());
        }

        // {TIMESTAMP_MINUS_<n><M|H|D>} / {TIMESTAMP_PLUS_<n><M|H|D>}: relative time stamp in the
        // same format as {TIMESTAMP}, anchored on the same 'now'. The former fixed names
        // (MINUS_30M, MINUS_1H..3H, MINUS_1D, PLUS_1H, PLUS_2H, PLUS_1D) are instances of this
        // rule and resolve to the same value (ADR-2026-12-02-1903). n is capped at four digits
        // so a typo cannot overflow DateTime; longer numbers stay a literal; ASCII digits only,
        // so IsKnownPlaceholder and int.Parse agree.
        // The whole TIMESTAMP family is formatted with the invariant (Gregorian) calendar:
        // TestRunner reads "yyyyMMdd_HHmmss" back as a Gregorian date for DateTime fields, so a
        // caller culture with another calendar (e.g. th-TH, year 2569) used to write a date
        // 543 years off. Under Gregorian cultures (de-DE, en-US, the plugin sandbox) the value
        // is unchanged (Codex review run 2, ADR-2026-12-02-1903).
        result = RelativeTimestampPattern.Replace(result, m =>
            ApplyOffset(now, m.Groups[1].Value, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), m.Groups[3].Value)
                .ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture));

        // Legacy-Aliase {CONTACT_ID} und {ACCOUNT_ID} für JS-Engine-Kompatibilität:
        // Erster registrierter Record vom entsprechenden Typ wird genutzt.
        // Neue Testfälle sollten {alias.id} verwenden.
        if (result.Contains("{CONTACT_ID}"))
        {
            foreach (var kv in ctx.Records)
            {
                if (kv.Value.EntityName.Equals("contact", StringComparison.OrdinalIgnoreCase))
                {
                    result = result.Replace("{CONTACT_ID}", kv.Value.Id.ToString());
                    break;
                }
            }
        }
        if (result.Contains("{ACCOUNT_ID}"))
        {
            foreach (var kv in ctx.Records)
            {
                if (kv.Value.EntityName.Equals("account", StringComparison.OrdinalIgnoreCase))
                {
                    result = result.Replace("{ACCOUNT_ID}", kv.Value.Id.ToString());
                    break;
                }
            }
        }

        // {RECORD:alias} -> Record-GUID aus dem generischen Registry
        result = RecordPattern.Replace(result, m =>
        {
            var alias = m.Groups[1].Value;
            if (ctx.Records.TryGetValue(alias, out var record))
                return record.Id.ToString();
            return m.Value;
        });

        // {alias.outputs.fieldname} -> ExecuteRequest-Output (A4). Optional [type=X]-Filter
        // für EntityReferenceCollection. VOR den anderen alias-Pattern weil sonst
        // {alias.fields.X} oder {alias.id} potentiell den Output-Token vorzeitig fressen
        // (matched aber wegen .outputs nicht — trotzdem Reihenfolge stabil halten).
        result = OutputAliasPattern.Replace(result, m =>
        {
            var alias = m.Groups[1].Value;
            var key = m.Groups[2].Value;
            var typeFilter = m.Groups[3].Success ? m.Groups[3].Value : null;
            if (!ctx.OutputAliases.TryGetValue(alias, out var outputs))
                return m.Value; // Alias unbekannt: unverändert lassen
            if (!outputs.TryGetValue(key, out var raw))
                throw new InvalidOperationException(
                    $"Platzhalter '{m.Value}': Output-Key '{key}' nicht im outputAlias '{alias}'. " +
                    $"Vorhanden: [{string.Join(", ", outputs.Keys)}]");

            // Type-Filter nur sinnvoll bei EntityReferenceCollection / List-Werten.
            if (typeFilter != null)
            {
                if (raw is EntityReferenceCollection erc)
                {
                    var match = erc.FirstOrDefault(er =>
                        string.Equals(er.LogicalName, typeFilter, StringComparison.OrdinalIgnoreCase));
                    if (match == null)
                        throw new InvalidOperationException(
                            $"Platzhalter '{m.Value}': kein EntityReference mit type='{typeFilter}' " +
                            $"in '{alias}.outputs.{key}'. Vorhanden: [{string.Join(", ", erc.Select(e => e.LogicalName))}]");
                    return match.Id.ToString();
                }
                throw new InvalidOperationException(
                    $"Platzhalter '{m.Value}': type-Filter nur bei EntityReferenceCollection unterstützt. " +
                    $"Tatsächlicher Typ: {raw?.GetType().Name ?? "null"}");
            }

            return FormatValueForPlaceholder(raw);
        });

        // {alias.fields.fieldname} -> Feldwert aus FoundRecords (VOR {alias.id})
        result = AliasFieldPattern.Replace(result, m =>
        {
            var alias = m.Groups[1].Value;
            var field = m.Groups[2].Value;
            if (ctx.FoundRecords.TryGetValue(alias, out var entity))
            {
                if (entity.Contains(field))
                {
                    // Kulturunabhängig wie {alias.outputs.x} und {RESULT:...}: ein
                    // DateTime per ToString() ergab unter de-DE "11.10.2026 15:34:33",
                    // auf dem Plugin-Server eine andere Form, und war als Erwartungswert
                    // nicht mehr als Zeitpunkt lesbar. bool bleibt "True"/"False" wie bisher.
                    var val = entity[field];
                    if (val is bool b) return b.ToString();
                    return FormatValueForPlaceholder(val);
                }
                throw new InvalidOperationException(
                    $"Platzhalter '{m.Value}': Feld '{field}' nicht im geladenen Record '{alias}'. " +
                    $"Geladene Felder: [{string.Join(", ", entity.Attributes.Keys)}]");
            }
            if (ctx.Records.ContainsKey(alias))
                throw new InvalidOperationException(
                    $"Platzhalter '{m.Value}' konnte nicht aufgelöst werden: " +
                    $"Alias '{alias}' existiert in Records, aber nicht in FoundRecords. " +
                    $"Verwende 'columns' auf der Precondition/CreateRecord oder " +
                    $"einen 'RetrieveRecord'-Step um Feldwerte nach dem Create zu laden.");
            return m.Value; // Alias unbekannt: Platzhalter unverändert lassen (könnte später aufgelöst werden)
        });

        // {alias.id} -> Record-GUID (Web Resource Format)
        result = AliasIdPattern.Replace(result, m =>
        {
            var alias = m.Groups[1].Value;
            if (ctx.Records.TryGetValue(alias, out var record))
                return record.Id.ToString();
            return m.Value;
        });

        // {GENERATED:name} -> Typ-spezifische Generierung, einmal erzeugt und wiederverwendet
        result = GeneratedPattern.Replace(result, m =>
        {
            var name = m.Groups[1].Value;
            if (!ctx.GeneratedValues.TryGetValue(name, out var existing))
            {
                existing = GenerateTypedValue(name);
                ctx.GeneratedValues[name] = existing;
            }
            return existing;
        });

        // {RESULT:alias.field} -> Feldwert aus einem gefundenen Record
        result = ResultPattern.Replace(result, m =>
        {
            var alias = m.Groups[1].Value;
            var field = m.Groups[2].Value;
            if (ctx.FoundRecords.TryGetValue(alias, out var entity))
            {
                var val = entity.Contains(field) ? entity[field] : null;
                return FormatValueForPlaceholder(val);
            }
            return m.Value;
        });

        // {ROW:fieldname} -> Wert aus der aktuellen Datenzeile (datengetriebene Tests)
        if (ctx.CurrentDataRow != null)
        {
            result = RowPattern.Replace(result, m =>
            {
                var fieldName = m.Groups[1].Value;
                if (ctx.CurrentDataRow.TryGetValue(fieldName, out var rowVal))
                    return rowVal?.ToString() ?? "";
                return m.Value;
            });
        }

        return result;
    }

    /// <summary>
    /// Löst Platzhalter in allen String-Werten eines Dictionaries auf.
    /// </summary>
    public Dictionary<string, object?> ResolveAll(
        Dictionary<string, object?> fields, TestContext ctx)
    {
        if (fields == null || fields.Count == 0)
            return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        var resolved = new Dictionary<string, object?>(fields.Count, StringComparer.OrdinalIgnoreCase);

        foreach (var kvp in fields)
        {
            resolved[kvp.Key] = kvp.Value switch
            {
                string s => Resolve(s, ctx),
                JToken jt when jt.Type == JTokenType.String
                    => Resolve(jt.Value<string>()!, ctx),
                _ => kvp.Value
            };
        }

        return resolved;
    }

    /// <summary>
    /// Erzeugt typ-spezifische Werte für {GENERATED:name}-Platzhalter.
    /// Bekannte Namen erzeugen realistische Daten, unbekannte einen 8-Zeichen-Hex-String.
    /// </summary>
    private string GenerateTypedValue(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "firstname": return _faker.Name.FirstName();
            case "lastname": return _faker.Name.LastName();
            case "email": return $"jbetest_{Guid.NewGuid().ToString("N").Substring(0, 8)}@example.com";
            case "phone": return _faker.Phone.PhoneNumber("+49 555 #######");
            case "mobile": return _faker.Phone.PhoneNumber("+49 151 ########");
            case "phone_international": return _faker.Phone.PhoneNumber("+## ### ########");
            case "number": return _faker.Random.Number(10000, 99999).ToString();
            case "company": return $"JBE Test {_faker.Company.CompanyName()}";
            case "text": return $"JBE Test {Guid.NewGuid().ToString("N").Substring(0, 12)}";
            case "guid": return Guid.NewGuid().ToString("N").Substring(0, 8);
            case "city": return _faker.Address.City();
            case "street": return _faker.Address.StreetAddress();
            case "zip": return _faker.Address.ZipCode();
            case "jobtitle": return _faker.Name.JobTitle();
            case "website": return $"https://jbetest-{Guid.NewGuid().ToString("N").Substring(0, 8)}.example.com";
            default: return Guid.NewGuid().ToString("N").Substring(0, 8);
        }
    }

    /// <summary>
    /// Formatiert einen nativen Dataverse-Wert für einen Platzhalter. Kulturunabhängig
    /// (InvariantCulture, DateTime als ISO-O), weil der Wert als Maschinenwert weiterläuft
    /// (Erwartungswert eines Asserts, Feldwert eines Steps) und die Culture des Aufrufers
    /// (CLI, Plugin-Server) nicht kontrollierbar ist.
    /// </summary>
    private static string FormatValueForPlaceholder(object? value)
    {
        if (value == null) return "";
        if (value is string s) return s;
        if (value is OptionSetValue osv) return osv.Value.ToString(CultureInfo.InvariantCulture);
        if (value is EntityReference er) return er.Id.ToString();
        if (value is DateTime dt) return dt.ToString("O", CultureInfo.InvariantCulture);
        if (value is Money m) return m.Value.ToString(CultureInfo.InvariantCulture);
        if (value is bool b) return b.ToString().ToLowerInvariant();
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }
}
