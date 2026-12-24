# Kisvasút az üzemtől a vevőig — terv

## Szándék

A térképi vevőhöz ma csak bérfuvar visz készterméket. A kisvasút legyen a nagy tömegű, olcsó út: a vonal az
üzemnél rakja fel a terméket, a vevőnél adja el felárral.

## Célok

1. **Terméket vivő vonal:** üzemtől (kiindulás) a termékét vevő üzemig (cél). A vonat az üzem eladatlan
   termékéből annyit rak fel, amennyit a vevő nyitott kereslete és a kocsi elbír; a vevőnél a telephelyi ár
   `BuyerPremium`-szorosát kapja. Üresen jár vissza.
2. **Állomásválasztás:** a pályavégnél előbb a vevő állomását kell kijelölni, utána az üzemét. Amíg a cél nincs
   meg, egy üzem ugyanúgy fogadóállomás, mint eddig — a meglévő építési sorrend nem változik.
3. **Párosítás:** vevőhöz csak az az üzem indíthat vonalat, amelynek termékét veszi. Vevő vagy üzem mint
   kiindulás máshová nem visz semmit.

## Nem cél

- Járatmérleg a termékvonalra (az a faanyagjáratoké), több megálló, visszfuvar.

## Kudarc volna

- A meglévő vonalak (rakodó→üzem, telephely→üzem, forrás→üzem) építése vagy mentése megváltozik.
- A vevő vagy az üzem lebontása rakott vonattal betölthetetlen mentést hagy.

## Megközelítés

A meglévő ellátóvonal-ág bővül: a „nem faanyagot vivő vonal” kiindulása mostantól telephely, forrás vagy üzem
(`SupplyYard`). A termék a felrakáskor hagyja el az üzemet és foglalja le a vevő keresletét, a pénz az
átadáskor jön. Külön vonaltípus új mentési mezőt és új mozgatókódot kérne ugyanezért.
