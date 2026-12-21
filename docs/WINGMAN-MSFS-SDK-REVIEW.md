# MSFS 2024 SDK 1.8.3 voor WingMan

## Installatie en vergelijking

Op 21 december 2026 is de officiële SDK Core 1.8.3 over 1.7.3 geïnstalleerd in `C:\MSFS 2024 SDK`. De Microsoft-handtekening van de MSI was geldig. De installatie eindigde met code 0 en `version.txt` meldt 1.8.3. De nieuwe native DLL is 84.480 bytes, heeft een andere SHA-256 dan die uit 1.7.3 en is geladen door de observatieclient in MSFS 2024 1.9.37.0. De vaste WingMan-fallback op de VPS is nog 1.7.3. [Officiële SDK-catalogus](https://sdk.flightsimulator.com/msfs2024/files/sdk.json)

De twee `SimConnect.h`-bestanden bevatten dezelfde **117 functiedeclaraties** en **49 ontvangtypen**. De enige inhoudelijke wijziging in het headerbestand is dat `SIMCONNECT_DATA_WAYPOINT.Flags` van `unsigned long` naar `unsigned int` ging. Beide zijn 32 bits op Windows. Microsoft noemt een waypoint-structuurcorrectie voor PS5. In de release notes voor Sim Update 7.4 staan ook een reparatie voor schokkerig bewegende SimObjects op lage snelheid en een WASM-bestands-API-fix. WingMan kan profiteren van soepeler aangeleverde beweging wanneer die fix op de gebruikte gegevensbron van toepassing is. De headervergelijking toont geen nieuwe native functie om vanuit WingMan aan te roepen. [SDK-release notes](https://docs.flightsimulator.com/msfs2024/retail/introduction/sdk-release-notes/) · [Sim Update 7.4](https://www.flightsimulator.com/su7-4/)

## Omvang van de inventarisatie

Ik heb de volledige openbare Retail-index doorzocht. Op het moment van de controle bevatte die **1.558 unieke SimVar-namen**, verdeeld over 15 categorieën, en **2.000 unieke Key Event-namen** in 13 categorieën. Ik heb ook alle 117 declaraties in het geïnstalleerde SimConnect-headerbestand vergeleken met 1.7.3. De openbare API-navigatie gaf 94 namen in negen rubrieken. Het headerbestand bevat daarnaast oudere functies en de documentatielijst bevat één anders gespelde functienaam. [SimVar-index](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/simulation-variables/#simvar-index) · [Key Event-index](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/key-events/key-events-index/) · [SimConnect-index](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simconnect/)

| SimVar-categorieën | Aantal |
| --- | ---: |
| Autopilot en assistentie, besturing, vliegmodel, algemene vliegtuiggegevens | 359 |
| Motoren, brandstof, elektra, remmen en landingsgestel, overige vliegtuigsystemen | 699 |
| Radio en navigatie | 275 |
| Camera, helikopters, ballonnen en luchtschepen, algemene gegevens en services | 225 |

De API-inventarisatie omvat algemeen systeemgedrag, events en data, cockpitinputs, communicatie, AI-objecten, navigatiefaciliteiten, vluchten, camera en debug. De index bevat ook schrijfopdrachten en gegevens die alleen gelden voor een specifiek toestel, specifieke uitrusting of een specifieke vluchtstatus. De livecontrole hieronder betreft alleen uitleesbare kandidaten voor WingMan op de geladen stock 787-10. [SimConnect-referentie](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simconnect/)

## Live waarnemingen met de stock 787-10

| Gegevens | Resultaat |
| --- | --- |
| `AIRSPEED BARBER POLE` en `BARBER POLE MACH` | Ongeveer 283 kt bij 38.000 ft, 323 kt bij 32.000 ft en 335 kt bij 30.100 ft. De bijbehorende Machwaarde bleef rond 0,885. |
| `AUTOPILOT AIRSPEED MIN CALCULATED` en `… MAX CALCULATED` | Beide gaven 0. Deze waarden leveren in deze vlucht geen bruikbare onder- of bovengrens. |
| `FLAPS CURRENT SPEED LIMITATION` en `REFERENCE SPEED MAX IAS GEAR DOWN` | Flaplimiet gaf −1 in de gemeten configuratie. De gear-down referentie gaf 280 kt. Vergelijking tijdens flap- en gearbeweging is nog nodig. |
| `INCIDENCE ALPHA`, `STALL ALPHA`, `STALL WARNING`, shaker-intensiteit | In het tweede meetpunt kwamen invalshoek en stall-invalshoek door als circa 0,53° en 10,03°. De waarschuwing en shaker waren uit. De reactie rond een naderende stall is uitsluitend offline getoetst. |
| `AUTOPILOT SPEED SLOT INDEX`, `AUTOPILOT VS SLOT INDEX`, `AUTOPILOT FLIGHT LEVEL CHANGE` | Beide slots gaven 1. FLC gaf 0 in deze vluchtstatus. Er is geen cockpitmodus gewijzigd om een andere stand uit te proberen. |
| `SimConnect_EnumerateInputEvents` | De 787 leverde 690 cockpit-inputs op twee pagina's, waaronder eigen inputs voor snelheid, Mach-modus, V/S, hoogte, heading en FLC. De inputs zijn alleen opgevraagd. |
| `AUTOTHROTTLE ACTIVE` en `AUTOPILOT THROTTLE MAX THRUST` | De generieke waarden gaven respectievelijk 0 en 100. Dit ene meetpunt legt de actieve 787-autothrottlemodus of beschikbare stuwkracht niet vast. |
| `AMBIENT WIND X/Y/Z`, `TOTAL WEIGHT`, `TURB ENG N1:1/2` | Deze velden gaven bruikbare waarden voor verdere vergelijking. N1 en stand van de throttle lever meten verschillende dingen. |

Er zijn geen volg-, camera- of autopilotcommando’s verstuurd. De live grenswaarden komen uit de simulator. Overeenstemming met alle markeringen op de PFD vraagt een vergelijking per toesteltype, inclusief andere flap-, gear- en vluchtconfiguraties. [Airspeed-SimVars](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/aircraft-simvars/aircraft-miscellaneous-variables/#airspeed) · [Vliegmodel-SimVars](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/aircraft-simvars/aircraft-flight-model-variables/) · [Autopilot-SimVars](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/aircraft-simvars/aircraft-autopilot-and-assistant-variables/)

## Verbeteringen voor WingMan

| Prioriteit | Voorstel en onderbouwing |
| --- | --- |
| 1 | **Toestelgrenzen naast de pilootlimieten.** Gebruik een gevalideerde barber pole met marge als extra bovengrens. Betrek de flap- en gearlimiet wanneer de configuratie die relevant maakt. Laat in de interface zien welke grens geldt. Controleer de 787-altitudereeks tegen de PFD en gebruik bestaande limieten zolang gegevens ontbreken. [Eerder snelheidsonderzoek](AIRCRAFT-SPEED-LIMITS-RESEARCH.md) |
| 2 | **Eerder herkennen dat de klim snelheid kost.** Gebruik de bestaande IAS-trend en throttle, aangevuld met N1 en een per toestel gevalideerde AoA-marge. Behoud de onmiddellijke 0 ft/min-opdracht op een stallwaarschuwing. Ontwerpwaarden zoals VS0 en VS1 beschrijven vaste configuraties. De waargenomen autopilot-minimumwaarde van 0 biedt geen dynamische ondergrens. [Vliegmodel-SimVars](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/aircraft-simvars/aircraft-flight-model-variables/) |
| 3 | **Cockpitmodus en terugmelding per toestel toetsen.** Lees actief IAS/Mach-, FLC-, V/S- of hoogtehoudgedrag en de actieve selector-slot uit waar betrouwbaar. Gebruik de openbare Input Event-functies om per toestel te bekijken welke bedieningsstatus beschikbaar is. Voeg pas een schrijfroute toe als bediening en terugmelding overeenkomen. [Input Event-API](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simconnect/api-reference/inputevents/) |
| 4 | **Hervatten en meten robuuster maken.** Breid de bestaande pauze- en reconnectafhandeling uit met expliciete simulatorstatus en verse eigen telemetrie. Vergelijk het windverschil dat WingMan uit koers en snelheid afleidt met de uitgelezen windvector. Test bij een bocht en bij windverandering voordat die vector de standaard wordt. [Systeemevenementen](https://docs.flightsimulator.com/msfs2024/flighting/programming-apis/simconnect/api-reference/general/simconnect_subscribetosystemevent/) |
| 5 | **Verkeersbronnen onderling vergelijken.** Vergelijk WingMan-relay, bestaande MSFS-feed en 787/TCAS-bronnen met gelijktijdige tijdstempels. Toon bron, ouderdom en kwaliteit van de positie. De nieuwe DLL geeft volgens de openbare documentatie geen algemene nieuwe route naar posities van alle multiplayer-toestellen. [Eerder TCAS-onderzoek](787-TCAS-DATA-RESEARCH.md) · [Asobo over multiplayer-SimVars](https://devsupport.flightsimulator.com/t/no-multiplayer-simobject-data-through-simconnect-requestdataonsimobjecttype/17869) |
| 6 | **Navigatiecontext als optionele hulp.** Gebruik luchthavens, banen en waypoints voor kaartoriëntatie en context bij het cirkelen. Een baangegeven zegt niets over terrein of obstakels langs de route. [SDK-facilityvoorbeelden](https://docs.flightsimulator.com/msfs2024/retail/samples-tutorials/samples/visualstudio/simconnect-samples/) |
