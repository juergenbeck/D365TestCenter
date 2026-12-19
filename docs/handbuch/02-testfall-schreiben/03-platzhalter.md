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
| `{ORG_URL}` | Organisationsadresse der Verbindung ohne Schrägstrich am Ende, etwa `https://contoso.crm4.dynamics.com` (nur im CLI-Pfad) |
| `{CURRENT_USER_ID}` | GUID des angemeldeten Benutzers (`systemuserid` aus WhoAmI) |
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

## Verbindung: ORG_URL und CURRENT_USER_ID

`{ORG_URL}` ist die Adresse, mit der der Lauf verbunden ist (`--org` der CLI),
ohne Schrägstrich am Ende. Ein Pack muss die Umgebung damit nicht mehr
ausschreiben und läuft unverändert auf Test und Abnahme:

```json
{ "action": "BrowserAction", "operation": "navigate",
  "url": "{ORG_URL}/main.aspx?pagetype=entityrecord&etn=account&id={acc.id}" }
```

`{ORG_URL}` kennt nur der CLI-Pfad. Im Plugin-Pfad (Custom API, CRUD-Trigger)
ist die Adresse nicht bekannt; ein Schritt, der `{ORG_URL}` dort verwendet,
endet mit einem Fehler statt mit einer falschen Adresse.

`{CURRENT_USER_ID}` ist die GUID des angemeldeten Benutzers, gelesen per
`WhoAmI` beim ersten Gebrauch und für den Lauf gemerkt. Damit lassen sich
Lookups auf `systemuser` setzen oder prüfen, ohne eine Benutzer-GUID im Pack:

```json
"fields": { "ownerid@odata.bind": "/systemusers({CURRENT_USER_ID})" }
```

```json
{ "action": "Assert", "target": "Record", "recordRef": "{RECORD:acc}",
  "field": "_ownerid_value", "operator": "equals", "value": "{CURRENT_USER_ID}" }
```

Im CLI-Pfad ist das der Benutzer oder Service Principal der Verbindung, im
Plugin-Pfad der Benutzer, unter dem das Plugin läuft. In UI-Tests ist der im
Browser angemeldete Benutzer (aus dem Anmeldezustand `--browser-state`) davon
unabhängig und kann ein anderer sein. Wer den Browser-Benutzer braucht, liest
ihn im Browser, etwa per `evaluate` aus
`Xrm.Utility.getGlobalContext().userSettings.userId`.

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
ist ein Tippfehler), bleibt er in Daten-Schritten **wörtlich** im String
stehen; `validate --pack` meldet ihn als `PLACEHOLDER_UNKNOWN`. In
`BrowserAction`-Schritten ist er dagegen ein Fehler des Schritts (nächster
Abschnitt).

## Platzhalter in BrowserAction-Schritten

In UI-Schritten löst der Runner Platzhalter in `url`, `expression`, `value`,
`selector`, `fallbackSelector`, `waitForSelector` und `name` auf, bevor der
Browser den Schritt ausführt. So springt ein UI-Fall zu dem Datensatz, den ein
`CreateRecord` eben angelegt hat:

```json
{ "stepNumber": 1, "action": "CreateRecord", "entity": "accounts", "alias": "acc",
  "fields": { "name": "JBE Test {TIMESTAMP}" } },
{ "stepNumber": 2, "action": "BrowserAction", "operation": "navigate",
  "url": "{ORG_URL}/main.aspx?pagetype=entityrecord&etn=account&id={acc.id}",
  "waitForSelector": "[data-id='header_title']" }
```

Bleibt nach der Auflösung ein Platzhalter übrig (unbekannter Alias, fehlende
Datenzeile, Tippfehler wie `{TIMESTMAP}`), bricht der Schritt mit
`BrowserAction '<feld>': Platzhalter nicht aufgelöst` ab, bevor der Browser
etwas tut. Eine wörtliche `{acc.id}` in der Adresse würde sonst eine falsche
Seite öffnen und still etwas anderes prüfen.

In `expression` (JavaScript) zählen dabei nur Platzhalter in bekannter Form
(`{acc.id}`, `{RECORD:acc}`, `{TIMESTAMP}`, ...); Code wie `({a}).a` oder
`() => { return 1; }` bleibt unverändert, ebenso ein Template-Literal wie
`` `${el.id}` ``. Vorsicht nur, wenn eine JavaScript-Variable so heißt wie ein
Alias des Tests: dann ersetzt der Runner `{alias.id}` auch im Template-Literal.

In `value`, `selector`, `fallbackSelector`, `waitForSelector` und `name` gilt
jede Platzhalterform als Platzhalter. Ein Freitext wie `Preis {netto}` in
`value` ist dort deshalb ein Fehler des Schritts. Die übrigen Felder (`caption`,
`highlightFields`, `hideSelectors`) werden nicht aufgelöst.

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
- **`{ORG_URL}` im Plugin-Pfad**: die Organisationsadresse kennt nur der
  CLI-Pfad, im Plugin-Pfad endet der Schritt mit einem Fehler.
- **Platzhalter in `caption`, `highlightFields`, `hideSelectors`** einer
  BrowserAction: werden nicht aufgelöst.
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
|  {ORG_URL}               -> https://contoso.crm4...com    |
|  {CURRENT_USER_ID}       -> GUID des Benutzers (WhoAmI)   |
|                                                           |
|  {GENERATED:firstname}   -> JBE Test Anna                 |
|  {GENERATED:email}       -> anna@example.com              |
|  {GENERATED:company}     -> JBE Test Muster GmbH          |
|  {GENERATED:guid}        -> neue GUID                     |
|                                                           |
+-----------------------------------------------------------+
```
