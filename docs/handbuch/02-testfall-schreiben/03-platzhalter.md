# Platzhalter

Platzhalter sind die dynamischen Elemente in deinen Testdaten. Sie werden
zur Laufzeit durch echte Werte ersetzt, Record-IDs, Zeitstempel, generierte
Namen. Ohne Platzhalter könntest du nur statische Tests schreiben.

## Übersicht

| Platzhalter | Löst auf zu |
|---|---|
| `{TIMESTAMP}` | Jetzt (UTC) im Format `yyyyMMdd_HHmmss_fff`, etwa `20260424_114532_017` |
| `{TIMESTAMP_MINUS_<n><E>}` | Zeitpunkt vor `n` Minuten (`M`), Stunden (`H`) oder Tagen (`D`), gleiches Format, etwa `{TIMESTAMP_MINUS_3D}` |
| `{TIMESTAMP_PLUS_<n><E>}` | Zeitpunkt in `n` Minuten, Stunden oder Tagen, gleiches Format, etwa `{TIMESTAMP_PLUS_1H}` |
| `{TIMESTAMP_COMPACT}` | Jetzt (UTC) ohne Trenner, `yyyyMMddHHmmssfff` |
| `{TIMESTAMP_ISO}` | Jetzt (UTC) als ISO 8601, etwa `2026-04-24T11:45:32.0170000Z` |
| `{alias.id}` | GUID eines per Alias registrierten Records |
| `{alias.fields.xxx}` | Feldwert eines Alias-Records (Datum als ISO-8601 `2026-10-11T15:34:33.0000000Z`, Zahlen mit Dezimalpunkt, unabhängig von der Spracheinstellung) |
| `{RECORD:alias}` | Ebenfalls GUID, aber für `recordRef` und Filter-Werte |
| `{GENERATED:firstname}` | Zufallsname mit "JBE Test"-Prefix |
| `{GENERATED:lastname}` | Zufallsname |
| `{GENERATED:email}` | Zufallsmail @example.com |
| `{GENERATED:phone}` | Testnummer `555-xxxx` |
| `{GENERATED:mobile}` | Testnummer `555-xxxx` |
| `{GENERATED:company}` | Zufälliger Firmenname |
| `{GENERATED:text}` | Zufallstext |
| `{GENERATED:guid}` | Neue GUID |

## TIMESTAMP

Der Klassiker für eindeutige Testdaten.

```json
"name": "JBE Test Account {TIMESTAMP}"
```

Löst sich z.B. zu `JBE Test Account 20260424_114532_017` auf.

**Warum überhaupt?** Wenn mehrere Testläufe parallel laufen (oder du
denselben Test mehrfach ausführst), kollidieren sonst z.B.
AutoNumber-freie Felder oder E-Mail-Uniqueness-Constraints. `{TIMESTAMP}`
macht jeden Testlauf-Datensatz eindeutig.

**Auch in E-Mail-Adressen:**

```json
"emailaddress1": "jbe_test_{TIMESTAMP}@example.com"
```

Löst sich z.B. zu `jbe_test_20260424_114532_017@example.com`.

**Varianten:**

- `{TIMESTAMP}`, jetzt
- `{TIMESTAMP_MINUS_<n><E>}`, vor `n` Einheiten, nützlich für LUW-Tests, wenn
  man "ältere" Quellen simuliert: `{TIMESTAMP_MINUS_30M}`, `{TIMESTAMP_MINUS_1H}`,
  `{TIMESTAMP_MINUS_3D}`
- `{TIMESTAMP_PLUS_<n><E>}`, in `n` Einheiten: `{TIMESTAMP_PLUS_2H}`, `{TIMESTAMP_PLUS_1D}`
- `{TIMESTAMP_COMPACT}`, jetzt ohne Trenner (`yyyyMMddHHmmssfff`)
- `{TIMESTAMP_ISO}`, jetzt als ISO 8601 (`2026-04-24T11:45:32.0170000Z`)

`n` ist eine Zahl mit einer bis vier Ziffern, `E` ist `M` (Minuten), `H`
(Stunden) oder `D` (Tage), in Großbuchstaben. Alle Abstände eines Aufrufs
beziehen sich auf denselben Zeitpunkt. `{TIMESTAMP}`, `{TIMESTAMP_COMPACT}` und
die Abstände sind UTC im gregorianischen Kalender, unabhängig von der
Spracheinstellung. Steht der Platzhalter allein in einem Datumsfeld, liest der
Runner den Wert als UTC-Zeitpunkt auf die Sekunde genau, die Millisekunden
entfallen.

Andere Schreibweisen wie `{TIMESTAMP_MINUS_3W}` oder `{TIMESTAMP_MINUS_12345D}`
löst die Engine nicht auf, sie gehen als Text weiter. `validate --pack` meldet
sie als `PLACEHOLDER_UNKNOWN`.

## Alias-Platzhalter

Nach einem `CreateRecord` kannst du auf den angelegten Record zugreifen:

```json
{ "stepNumber": 1, "action": "CreateRecord", "entity": "accounts",
  "alias": "acc", "fields": { "name": "JBE Test {TIMESTAMP}" } },

{ "stepNumber": 2, "action": "CreateRecord", "entity": "contacts",
  "alias": "con",
  "fields": {
    "firstname": "JBE Test",
    "lastname":  "Kontakt",
    "parentcustomerid_account@odata.bind": "/accounts({acc.id})"
  }
}
```

`{acc.id}` wird zur GUID des vorher angelegten Accounts.

### Zwei Schreibweisen für die GUID

```json
"value": "{acc.id}"           // klassisch, funktioniert überall
"value": "{RECORD:acc}"       // Alternative, gleicher Effekt
```

Beide liefern die gleiche GUID. `{RECORD:acc}` ist etwas expliziter und
wird bevorzugt in `Assert.recordRef`-Kontexten verwendet. In @odata.bind-
Pfaden funktioniert nur `{acc.id}`.

### Feldwerte per Alias

Wenn du ein Feld eines vorher angelegten Records brauchst:

```json
"value": "{con.fields.emailaddress1}"
```

Das liefert den Wert des `emailaddress1`-Felds aus dem Alias `con`.

**Voraussetzung:** das Feld muss beim `CreateRecord` entweder mitgegeben
oder per `columns` zurückgelesen worden sein:

```json
{ "action": "CreateRecord", "entity": "contacts", "alias": "con",
  "fields": { "firstname": "Anna", "lastname": "Meier" },
  "columns": ["contactnumber"]
}
```

Danach ist `{con.fields.contactnumber}` die Server-generierte AutoNumber.

## GENERATED-Platzhalter

Für realistisch wirkende, aber als Test erkennbare Testdaten.

| Platzhalter | Beispielwert |
|---|---|
| `{GENERATED:firstname}` | `JBE Test Anna` |
| `{GENERATED:lastname}` | `Mustermann5821` |
| `{GENERATED:email}` | `anna.mustermann5821@example.com` |
| `{GENERATED:phone}` | `555-4728` |
| `{GENERATED:mobile}` | `555-9183` |
| `{GENERATED:company}` | `JBE Test Muster GmbH 8273` |
| `{GENERATED:text}` | `Lorem ipsum dolor sit amet, ...` |
| `{GENERATED:guid}` | `3f2a1b4e-9c27-40d1-b9a2-0e5fa2c4a1d3` |

**Wichtig:** `{GENERATED:firstname}` hängt automatisch "JBE Test" vor.
Das ist Absicht, die Konvention macht Testdaten im Dataverse sofort als
Test erkennbar.

## Kombinationen

Du kannst Platzhalter frei kombinieren:

```json
"fields": {
  "emailaddress1":  "{GENERATED:firstname}_{TIMESTAMP}@example.com",
  "mobilephone":    "{GENERATED:mobile}",
  "description":    "Erzeugt von Test {alias_if_exists} am {TIMESTAMP}"
}
```

Das liefert z.B.:

```
emailaddress1:  "JBE Test Anna_2026-04-24T11:45:32Z@example.com"
mobilephone:    "555-9183"
description:    "Erzeugt von Test {alias_if_exists} am 2026-04-24T11:45:32Z"
```

Wenn ein Platzhalter nicht aufgelöst werden kann (z.B. `{alias_if_exists}`
ist ein Tippfehler), bleibt er **wörtlich** im String stehen.

## Platzhalter in Filtern

Auch in `Assert.filter` und `WaitForRecord.filter` funktionieren alle
Platzhalter:

```json
"filter": [
  { "field": "accountid",     "operator": "eq", "value": "{acc.id}" },
  { "field": "emailaddress1", "operator": "eq", "value": "{con.fields.emailaddress1}" }
]
```

## Was NICHT geht

- **Arithmetik**: `{acc.id + 1}`, nicht unterstützt.
- **Fällt zurück auf alten Wert**: wenn du den Record zwischendurch
  änderst, zeigt `{alias.fields.x}` den Wert zum Zeitpunkt des letzten
  `CreateRecord` / `RetrieveRecord`, nicht den aktuellen DB-Stand.
  Für aktuelle Werte: `RetrieveRecord` einschieben.
- **Verschachtelte Platzhalter**: `{alias.{name_var}.id}`, nicht
  unterstützt.
- **In Zahlen-Feldern**: `"numberofemployees": "{TIMESTAMP_COMPACT}"` geht
  nicht, weil das Feld eine echte Zahl erwartet, und Platzhalter produzieren
  Strings. Workaround: hardcode die Zahl oder nutze `columns` für
  dynamische Werte.

## Cheatsheet

```
+--- Platzhalter-Kurzübersicht ----------------------------+
|                                                           |
|  {TIMESTAMP}             -> 20260424_114532_017           |
|  {TIMESTAMP_MINUS_1H}    -> 20260424_104532_017           |
|  {TIMESTAMP_MINUS_3D}    -> 20260421_114532_017           |
|                                                           |
|  {acc.id}                -> GUID von Alias 'acc'          |
|  {acc.fields.name}       -> Feldwert 'name' von 'acc'     |
|  {RECORD:acc}            -> GUID von Alias 'acc'          |
|                                                           |
|  {GENERATED:firstname}   -> JBE Test Anna                 |
|  {GENERATED:email}       -> anna@example.com              |
|  {GENERATED:company}     -> JBE Test Muster GmbH          |
|  {GENERATED:guid}        -> neue GUID                     |
|                                                           |
+-----------------------------------------------------------+
```
