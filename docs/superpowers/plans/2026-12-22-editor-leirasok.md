# 8. szakasz: a szerkesztő leírásainak rendbetétele

**Cél:** egy útmutató, amely a mostani 11 oldalt írja le; a túlhaladott tervek eltűnnek, a máshol nem szereplő, ma is igaz tudásuk átkerül.

**Alap:** `docs/editor-review-2026-12-20.hu.md`, 8. lépés. Csak leírás és egy kódmegjegyzés változik, a program nem.

## Amit a mostani leírások rosszul mondanak

- `docs/rule-editor.md` (829 sor) a régi, 16 oldalas menüt és a „Típusok”, „Pálya”, „Játékparaméterek” neveket használja. Olyan elemeket is leír, amelyek már nincsenek a kódban: „Képlet használata”, „Visszaállítás a mintára”, `authoring.formulas`. A 2026-10-16-i toldalékai a külön szabályleírásokat ismétlik.
- `docs/system-dynamics.md` a megszűnt Szabályműhelyt, a „Világ beolvasása” és a „Tesztvilág mentése” gombot írja le.
- `docs/editor-architecture.md` a `SceneSession`, `RuleLibrarySession`, `SceneView` típusokra épít, ezek már nincsenek a kódban; mellettük három novemberi lezárási jegyzőkönyv áll.
- A README-k és a `GameRules/README.md` régi darabszámokat (29 szabály, 203 és 281 gráf, 51 szám) és 5-ös projektverziót írnak. A csomagolt projektben most 31 szabály, 404 gráf, 172 szám és 19-es séma van.

## Törlés (6 fájl, 890 sor)

| Fájl | Sor | Miért | Ami átkerül az útmutatóba |
| --- | --- | --- | --- |
| `docs/editor-ux-redesign.md` | 196 | „Elavult” jelölésű terv a megszűnt Szabályműhelyről | semmi |
| `docs/editor-system-model.md` | 126 | „Elavult” jelölésű terv | a `system-model.json` és az `--export-system-model` rövid leírása |
| `docs/editor-rule-migration-plan.md` | 184 | „Archivált” jelölésű átállási terv, az átállás megtörtént | semmi |
| `docs/editor-object-model.md` | 177 | megszűnt lapok és elvégzett átállás | a `[Rule…]` jelölések táblázata, új objektum felvétele |
| `docs/rule-building-blocks.md` | 82 | az első terv, 83 szabályos leltárral | a „mikor, hol, ha, akkor” és a végrehajtási sorrend |
| `docs/unified-rule-cards.md` | 125 | a régi listakártyák és egy októberi jegyzőkönyv | a kikapcsolás kétféle jelentése, a fix eredmény |

A git előzményeiben mind megmarad.

## Átírás

1. **`docs/rule-editor.md`**: újraírás kb. 250–300 sorban, az oldalak sorrendjében: közös keret, Világ, Játék, Szabályok, Kapcsolatok, Esős próba, mentés és alkalmazás, új objektum a kódból. Minden gombnév a kódból ellenőrizve. A témánkénti részletekre hivatkozik (`traffic-rules`, `tree-*`, `environment-rules`, `logistics-rules` stb.), nem ismétli őket.
2. **`docs/system-dynamics.md`**: a felületi részek helyett hivatkozás; a formátum, a futtatás és a parancssor marad.
3. **`docs/editor-architecture.md`**: a mostani típusnevek; a novemberi jegyzőkönyvek kikerülnek.
4. **Kisebb javítások:** `presentation-bindings`, `traffic-rules`, `environment-forest-coupling` (oldalnevek), `GameRules/README.md`, `README.md`, `README.hu.md` (darabszámok helyett olyan szöveg, amely nem avul el), `docs/README.md` (tárgymutató), `ForesTycoon.Rules/WorldRules.cs:10` (hivatkozás).
5. A `docs/references/opening-scene/README.md` lépésnapló: elejére egy mondat, hogy az oldalnevek az akkori felületé.

## Marad

- A dátumozott átnézések (`*-review-*`) és a szakasztervek, mert az akkori állapotot rögzítik.
- A témánkénti szabályleírások. Tartalmukat ez a szakasz nem ellenőrzi újra, csak az oldalneveket.
- A nem a szerkesztőről szóló régi tervek (fák, látvány, motor).

## Ellenőrzés

- Szkript: minden „**Gomb**” és oldalnév szerepel a szerkesztő kódjában; nincs megszakadt belső hivatkozás és horgony az átírt fájlokban; a törölt nevekre csak dátumozott irat hivatkozik.
- A leírt parancsok lefutnak (`--check-editor-coverage`, `--validate-project`, `--export-system-model`).
- Build és `ArchitectureTests`, mert egy kódmegjegyzés változik. Független átnézés a végén.
