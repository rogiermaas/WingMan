# WingMan tijdens een formatievlucht

**Stand op 22 december 2026.** De nieuwe indeling zit inmiddels in de lokale Windows-client. Onderstaande ontwerpbespreking beschrijft de eerdere situatie. Zie [gebruik en bediening](WINGMAN-USAGE.md) voor de huidige functies en [serverinstellingen](WINGMAN-DEPLOYMENT.md) voor diagnostiek.

De standaardadapter gebruikt de [SimConnect AP-events](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/key-events/aircraft-autopilot-and-flight-assistance-events/). Het PMDG-profiel is afgeleid uit de geïnstalleerde NG3-header. Voor de experimentele FCU-profielen zijn de openbare MobiFlight-tabellen voor [Fenix A320](https://hubhop.mobiflight.com/aircraft/msfs/fenixsim/a320/autopilot/), [iniBuilds A350 in 2024](https://hubhop.mobiflight.com/aircraft/msfs/inibuilds/a350-2024/autopilot/) en [A350 in 2020](https://hubhop.mobiflight.com/aircraft/msfs/inibuilds/a350-2020/autopilot/) geraadpleegd. Controle met nagebootste waarden zegt niets over de reactie van een specifieke geïnstalleerde toestelversie.

Ontwerpbespreking van 21 december 2026 voor de Windows-client en de relay. Gebruik de [klikbare proefversie](../artifacts/WingMan-layout-preview.html) lokaal. De [bron van het ontwerp](../design/wingman/index.html) werkt ook rechtstreeks in een browser. Alle voorbeeldtoestellen en statusmeldingen zijn fictief. De proefversie kan geen verbinding met de simulator of de relay maken.

## Wat de piloot in één oogopslag moet kunnen zien

**Wie volg ik, waar moet ik zijn en wat doet WingMan nu?** Die vragen bepalen de indeling. Links kies je een toestel. Rechts staan de positie, beweging en gekozen formatie. De onderste regel geeft aan of WingMan mag sturen en wie aan zet is. Achter het pijltje staan de instellingen die je vooral vóór de vlucht gebruikt. Het statusvenster en de meldingen hebben elk een eigen taak. De huidige beperking hoort direct in beeld, de voorgeschiedenis hoort in Messages.

| Probeer dit | Wat je kunt controleren |
| --- | --- |
| Kies **Inlopen** en zet de hoogteslider op +500 ft | De horizontale tijd blijft 00:45. De hoogte vraagt 02:04. De grote ETA wordt 02:04. |
| Kies **Formation → Left echelon** en wissel tussen N en Track | De groene plek ligt links achter de lead. De kaart draait, de gewenste positie en beide tijden blijven gelijk bij het draaien. |
| Kies **Horizon**, open de instellingen en klik in de demo op **Follow user** | De feed gaat van 1 naar 10 Hz. Auto gaat van 3 naar 12 samples. Klik op het aantal om ook de snelheidscontrole te zien. |
| Kies **In formatie**, **Voor de lead** en **Lead loopt uit** | De indicatie wisselt tussen een stabiele afstand, koers vasthouden en een snelheidsbeperking. |
| Kies **Signaal weg**, daarna **Signaal terug** | Hervatten is alleen mogelijk als de opdracht nog bestaat. Herhaal met Cancel resume. |
| Kies **Snelheidsconflict** of **Onregelmatige timing** | Bij onderling strijdige beweging verdwijnt de ETA. Onregelmatige tijdstippen bepalen hoeveel metingen in het venster passen. |
| Kies **Cirkelen** | De werkelijke straal kan groter zijn dan de gevraagde. De groene cirkel verschijnt en de formatieafstanden blijven bewaard. |
| Probeer **Hide list**, **Compact**, **Dark** en **System** | De lijst en de minimale weergave zijn onafhankelijk. Het thema volgt de systeemvoorkeur ook tijdens gebruik. |

De demo toont momentopnamen. Een scenario kiezen zet de voorbeeldvlucht in de bijbehorende toestand. Het is geen integratie van de vliegtuigfysica. Pin, updates, de scan en het AP-venster demonstreren de bediening. De browser onthoudt alleen de themakeuze lokaal als opslag beschikbaar is. De eigen formatie blijft gedurende de geopende demo bewaard. De getoonde versienummers illustreren de update. Er wordt niets geïnstalleerd.

## Bevindingen uit de huidige client

| Onderdeel | Wat ik in de bron aantrof | Voorgestelde aanpak |
| --- | --- | --- |
| Verbinden | MSFS en de relay verbinden automatisch. Lokale MSFS-discovery begint in het hoofdvenster met `wantTraffic = false`. Na inschakelen volgt elke vijf seconden een scan. | Start lokaal zoeken bij een filter dat MSFS toont en een geladen vlucht. Stop overbodige scans in WingMan-only. Blijf een al gekozen lokaal doel uitlezen. Laat de gebruiker altijd handmatig vernieuwen. |
| Doel kiezen | De lijst gebruikt identiteit per bron. De positiekaart kan een andere selectie tonen dan het toestel waarvoor de regeling actief is. | Houd de actieve lead zichtbaar en vast tot Stop. Laat een naam zonder positie wel zien met een concrete reden. Sorteer op afstand of naam en houd het geselecteerde toestel in beeld. |
| Delen | De relay verspreidt publieke posities in de buurt tot 100 NM. Een volger krijgt de gekozen lead frequenter. Ook met Followable uit ontvangt de relay een positie voor discovery. | Maak dit zichtbaar bij uitschakelen. Toon bij de lead alleen de namen en horizontale afstanden van volgers. Laat een ontbrekende of te oude afstand vervallen. Een oudere server kan nog steeds de naam tonen. |
| Sturen | WingMan werkt per as met selectoren. AP master en autothrottle blijven onder de piloot. Standaard SimConnect en PMDG hebben verschillende terugmelding. | Toon aangevraagde assen en werkelijke cockpitwaarden apart. Gebruik bij een onbekende A/T-stand een onbekende status. Geef bij een mislukte bevestiging één concrete reden. |
| Inhalen | De regeling houdt bij een overshoot de koers vast en vertraagt. Bij koersverschil kan handmatig herpositioneren nodig zijn. | Laat vóór een verwachte passage het open cirkeltje zien. Tijdens Ahead hold verdwijnen misleidende aankomsttijden. Laat de gebruiker zien wanneer de lead weer voor hem moet komen. |
| Hoogte | De gewenste hoogte komt uit de relatieve geometrische hoogte. De gekozen cockpit-ALT wordt bijgesteld met die fout. Het toestel kan selectors met stappen van 100 ft hebben. | Houd 10 ft resolutie voor de wens. Toon werkelijke afwijking en bereikbaarheid apart. Een wens van +10 ft is geen gegarandeerde nauwkeurigheid. |
| Vermogen | De regeling kijkt bij klimmen naar IAS-trend, snelheidsdoel, throttle en stall warning. Bij onvoldoende vermogen volgen stappen van 200 ft/min. In actieve V/S kan een stallwaarschuwing direct nul V/S vragen. | Laat de effectieve klimlimiet ook de ETA begrenzen. Meld begin en einde van een beperking. Trek geen conclusies over beschikbare stuwkracht uit één hendelstand of uit de throttle van de lead. |
| Signaalverlies | Met Auto-resume aan kan WingMan wachten en dezelfde lead opnieuw koppelen. Met Auto-resume uit kan de huidige code onder omstandigheden onbeperkt verder rekenen met de laatst bekende koers en snelheid. | Mijn voorkeur is dat nieuwe opdrachten stoppen bij verlies van betrouwbare beweging. Auto-resume bepaalt dan alleen of automatisch hervatten mag. Toon de ouderdom van de laatste meting. Maak doorvliegen op geschatte gegevens desgewenst een aparte expliciete keuze met tijdslimiet. Dit verandert bestaand gedrag en is alleen in de demo uitgewerkt. |
| Updates | De client vraagt zelf elke vijf minuten naar een versie. Download, verificatie, herstart en een eenmalige hervatting bestaan al. De lokale werkversie bevat ook opruimwerk. | Toon alleen bij een beschikbare update de 60 seconden en Skip for now. Voorkom opnieuw aftellen voor dezelfde overgeslagen versie tijdens de vlucht. Neem de actuele volgkeuze pas bij de overdracht over. |
| Bewaren | De client bewaart voorkeuren per Windows-gebruiker. De cirkelgrens zit op nul als de optie uitstaat. De laatste ingestelde grens kan dan bij herstart verloren gaan. | Bewaar aan/uit en de laatste drempel apart. Bewaar thema, venster en eenheden algemeen. Bewaar snelheidslimieten, V/S en vliegtuigadapter per toestel. Een profiel mag op zichzelf nooit het volgen aanzetten. |

Relevante bronbestanden zijn [MainForm](../src/EscortPlane2024/MainForm.cs), [de netwerkafhandeling](../src/EscortPlane2024/MainForm.Network.cs), [de relay](../relay/main.go), [FollowerController](../src/EscortPlane2024/FollowerController.cs), [GuidanceController](../src/EscortPlane2024/GuidanceController.cs), [cirkelen](../src/EscortPlane2024/GuidanceController.Orbit.cs) en [TargetEstimator](../src/EscortPlane2024/TargetEstimator.cs).

## Wat de positiekaart betekent

Het blauwe vliegtuig is de lead. Geel is je eigen vliegtuig. Het gestippelde groene vierkant is je gekozen formatieplek, gemeten ten opzichte van de grondkoers van de lead. De straal van de buitenste ring staat linksonder. De binnenste heeft de halve straal. De kaart kiest een schaal waar de gewenste plek en beide toestellen op passen.

Het open cirkeltje laat bij voldoende zichtbare verplaatsing zien waar je over tien seconden ten opzichte van de lead uitkomt, bij gelijkblijvende beweging. De strook rechts geeft de verandering in onderlinge afstand. Onder 2 ft/s verdwijnt de trend. Als de afstand gelijk blijft kan er nog wel zijdelingse beweging zijn. De positiekaart en de afwijkingen blijven daarom beschikbaar. De positie van de lead en de gewenste formatieplek mogen nooit worden verwisseld in de berekening.

De sliderkleuren hebben een beperkte betekenis. Groen geeft nul aan en geel een afwijking. Het getal en het teken blijven zichtbaar. De muis klikt rond het midden makkelijk op nul. Pijltjestoetsen geven de exacte tussenstappen. Een druk op de 0-toets tijdens bediening centreert de actieve slider.

## ETA naar de gekozen plek

De horizontale afstand tot de lead verschilt van de resterende weg naar de ingestelde plek. De proefversie projecteert de relatieve grondsnelheidsvector op de richting naar die plek. Bij een duidelijke passage ernaast, een bocht, onbetrouwbare data, een te lage naderingssnelheid of een onbereikbare hoogte verschijnt geen betrouwbare totaaltijd. Een cirkel heeft een straal en geen aankomsttijd.

De hoogtetijd gebruikt de resterende hoogtefout en de **relatieve** V/S in de goede richting. De automatische stand begrenst die met de ingestelde maximale V/S en een eventuele vermogensbeperking. Bij een nieuwe opdracht in tegengestelde richting kan de demo een geplande V/S gebruiken. Dan staat er een ~ bij de hoogtetijd. Bij handmatige V/S telt alleen werkelijk gemeten nadering. Dit blijft een benadering door afremmen, bochten en hoogtevangst.

De twee bewegingen vinden tegelijk plaats. De langste tijd bepaalt de ETA. In het voorbeeld vliegt de volger 120 ft lager en klimt hij 300 ft/min sneller dan de lead. Voor dezelfde hoogte is 24 s nodig. Bij +500 ft moet hij 620 ft winnen, dus 124 s. Bij +10 ft zijn het 26 s. De horizontale 45 s blijven in dat laatste geval bepalend.

Voor de productieversie zou ik bij snel wisselende metingen de tijd rustig bijwerken en een nieuwe instelling meteen doorrekenen. Bij dezelfde positie maar een grote resterende relatieve snelheid hoort een passage-indicatie. De demo gebruikt voor deze controle 30 ft horizontaal en 15 ft verticaal. Deze grenzen en het tijdelijk onderdrukken van ETA bij een voorspelde misser zijn ontwerpwaarden. De bestaande regelaar heeft eigen criteria voor FOLLOW.

## Wat de vluchtlogs over smoothing leren

Ik heb de eigen positie en gemelde grondsnelheid (GS) uit twee eerdere lokale sessies vergeleken. De [analyse](../design/wingman/replay-motion.py) leest bestanden alleen en schrijft geen coördinaten, pilootnamen of vliegroutes weg. Voor iedere reeks van twaalf opeenvolgende metingen vergelijkt het script vier lineaire schattingen met de nieuwste gemelde GS. Het toestel moest in de lucht zijn met de simulator op 1×. Verder selecteerde ik op 100 tot 600 kt, onderlinge tijdstappen van 40 tot 250 ms, hoogstens 2 kt variatie in de gemelde GS en geen herhaalde opeenvolgende posities. De vensters overlappen.

| Aantal | Duur bij exact 10 Hz | Mediane absolute afwijking, sessie A | Sessie B |
| --- | ---: | ---: | ---: |
| 3 | 0,2 s | 19,18 kt | 13,93 kt |
| 5 | 0,4 s | 9,30 kt | 7,54 kt |
| 8 | 0,7 s | 4,83 kt | 3,76 kt |
| 12 | 1,1 s | 2,17 kt | 1,81 kt |

A bevatte 24.330 bruikbare vensters en B 9.000. De mediane tijdstap was in beide 124,5 ms. Twaalf punten besloegen in de logs mediaan circa 1,25 s. De meettijd is de lokale ontvangsttijd. Afwijkende intervallen tussen simulatorframes en ontvangst kunnen deze uitkomsten beïnvloeden. De gemelde GS is een vergelijkingswaarde. De tabel meet de afwijking van een losse snelheidsberekening op het eigen toestel. Er volgt geen gemeten fout van de automatische piloot of nauwkeurigheid van een online lead uit. De huidige regeling combineert al de gemeten beweging met een direct gemelde GS wanneer de twee voldoende overeenkomen.

**Ontwerpbesluit.** Laat de positie dichtbij snel reageren en controleer de snelheid over een afzonderlijke tijdreeks. Gebruik voor de positie tot 0,5 NM 3 samples, tot 2 NM 5, tot 10 NM 8 en daarboven 12. Een marge van 10% rond de grenzen voorkomt heen en weer schakelen. De automatische vensters gaan tot 1,1 s waar dat kan met minimaal drie metingen. Bij 1 Hz vragen zelfs drie posities twee seconden. Een bevestigde bocht beperkt de geschiedenis tot vijf. De vaste stand blijft 3 tot 30.

De aparte snelheidscontrole kijkt in de demo tot twaalf posities terug, ook als het gekozen positievenster drie is. Bij bevestigde beweging gebruikt de demo de gemelde GS. Bij strijdige gegevens vervalt de ETA. De voorbeeldmarge is de grootste van 15 kt en 5%. Voor daadwerkelijke automatische besturing moet een replay nog uitwijzen hoe lang een afwijking moet aanhouden en hoe vaak dit onterecht zou ingrijpen. Plak deze drempel niet rechtstreeks op ieder nieuw pakket.

De [synthetische vergelijking](../design/wingman/smoothing-study.cjs) laat ook de keerzijde zien. Bij een ideale bocht van 2°/s met gelijkmatige tijdstappen loopt de richting uit een lineaire fit over twaalf punten bij 10 Hz circa 1,1° achter. Bij vijf punten is dat 0,4°. De huidige bochtdetectie toetst een aantal graden **per meting**. Een grens in graden per seconde en een minimale meetduur maken de uitkomst minder afhankelijk van de bronfrequentie.

## Welke gegevens SimConnect kan leveren en ontvangen

De lokale SDK is 1.8.3. De [officiële SDK-catalogus](https://sdk.flightsimulator.com/msfs2024/files/sdk.json) noemt dezelfde Core-versie. De geïnstalleerde header bevat 117 SimConnect-functiedeclaraties. De eerdere [SDK-inventarisatie](WINGMAN-MSFS-SDK-REVIEW.md) bevat de volledige categorietelling, de eerder gemeten 787-waarden en de vergelijking met 1.7.3. Onderstaande selectie is voor WingMan relevant.

| Richting | Gegevens en bediening | Toepassing en grens |
| --- | --- | --- |
| Simulator naar WingMan | Positie, geometrische en aangegeven hoogte, AGL, koers over de grond, heading, GS, IAS, TAS, Mach, V/S, druk en temperatuur | Vergelijk beide grondvectoren. Houd ware koers, magnetische heading en cockpit-ALT uit elkaar. Gebruik voor cirkelen de AGL van de lead. [Vliegtuigvariabelen](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/aircraft-simvars/aircraft-miscellaneous-variables/) |
| Simulator naar WingMan | Barber pole, flaps, gear, stall warning, invals- en stallhoek, motorwaarden en hendelstanden | Toon de beperkende bron. De onderste lintmarkering is niet universeel beschikbaar. Controleer flap- en gearlimieten per toestelconfiguratie voordat ze actief sturen. [Vliegmodel](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/aircraft-simvars/aircraft-flight-model-variables/) |
| Simulator naar WingMan | AP master, ingestelde waarden, actieve modi, IAS/Mach, V/S, ALT HOLD, slots, A/T en toestelspecifieke gegevens | Vergelijk aangevraagd en teruggemeld. Een actieve modus, een ingeschakelde schakelaar en een wijzigende selector hebben elk een andere betekenis. [Autopilot-SimVars](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/aircraft-simvars/aircraft-autopilot-and-assistant-variables/) |
| Simulator naar WingMan | Pauze, geladen toestel, vluchtstart en -stop, toegevoegde en verdwenen objecten | Schakel gegevensabonnementen mee met de vlucht. Verwerp oude doelen bij een identiteitswissel. [Systeemevenementen](https://docs.flightsimulator.com/msfs2024/flighting/programming-apis/simconnect/api-reference/general/simconnect_subscribetosystemevent/) |
| WingMan naar simulator | De standaardadapter gebruikt `AP_SPD_VAR_SET`, `AP_MACH_VAR_SET`, `HEADING_BUG_SET`, `AP_ALT_VAR_SET_ENGLISH`, `AP_VS_VAR_SET_ENGLISH` en zo nodig `AP_PANEL_VS_ON`. | Lees terug wat is overgenomen. Houd AP master en autothrottle bij de piloot. De PMDG 737 gebruikt eigen events. [AP-events](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/key-events/aircraft-autopilot-and-flight-assistance-events/) |
| WingMan naar simulator | Schrijfbare objectvelden, toestelgebonden Input Events en aparte voorzieningen voor AI, camera en navigatie | Inventariseer toestelspecifieke ingangen eerst alleen-lezen. Posities overschrijven of de camera overnemen past niet bij normaal formatievliegen. [Objectdata](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simconnect/api-reference/events-and-data/simconnect_setdataonsimobject/) en [Input Events](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simconnect/api-reference/inputevents/) |
| Andere toestellen naar WingMan | Lokale MSFS-objecten kunnen beperkte gegevens hebben. De relay levert de eigen gegevens die WingMan-clients bewust doorgeven, inclusief GS, track, V/S en waar aanwezig AGL en throttle. | Een zichtbaar label bewijst geen bruikbare positie. De gegevens van het eigen vliegtuig zijn niet automatisch beschikbaar voor andere multiplayers. [Multiplayerbeperkingen](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/simulation-variables/#note-on-simvars-in-multiplayer) |

## Wat ik van andere programma’s zou overnemen

| Voorbeeld | Idee voor WingMan | Stand |
| --- | --- | --- |
| [ForeFlight](https://support.foreflight.com/hc/en-us/articles/4406036663063-What-traffic-features-does-ForeFlight-Mobile-offer) projecteert verkeer vooruit | Relatieve beweging met een korte horizon van 10 s. Een langere horizon wordt bij korte volgafstanden al snel onoverzichtelijk. | In de proefversie |
| [Little Navmap](https://www.littlenavmap.org/manuals/littlenavmap/release/2.6/en/COMPASSROSE.html) combineert de kompasroos met koers en afstandsringen | Twee ringen, de lead in het midden en een wissel tussen noord en de eigen grondkoers boven. | In de proefversie |
| [JoinFS](https://www.joinfs.net/en/manual/) gebruikt een compacte verbindingsbalk met verdiepende weergaven | Een klein venster tijdens de vlucht met de lead, afstand, hoogteverschil, ETA en Stop. Lijst apart inklapbaar. | In de proefversie |
| [iRacing Relative](https://support.iracing.com/support/solutions/articles/31000167257-black-box-screen-information-and-controls) toont onderlinge verschillen | Laat ook de lead in één oogopslag zien wie achter hem vliegt en hoe ver. Later een kleine indicatie of de formatie uiteenvalt. | Namen en afstanden gesimuleerd. De nieuwe relayboodschap moet nog aan de client worden gekoppeld. |
| [Windows-thema’s](https://learn.microsoft.com/en-us/windows/apps/design/style/color) volgen de voorkeur van de gebruiker | System, Dark en Light. Laat ook meldingen en uitklapvensters meeschakelen. Houd het instrument in beide thema’s donker met een vaste kleurbetekenis. | In de proefversie |
| [Volanta](https://volanta.app/features/) maakt terugkerende vliegmaatjes herkenbaar | Optioneel lokaal favorieten markeren op stabiele WingMan-ID. Geen automatische start bij een overeenkomstige naam. Geen openbaar vluchtarchief nodig. | Voorstel |
| [OBS Replay Buffer](https://obsproject.com/kb/obs-studio-overview) bewaart een terugblik op verzoek | Houd lokaal bijvoorbeeld de laatste 90 s met relatieve afwijkingen, selectoren en modi in het geheugen. Bewaar alleen bij een fout of op verzoek en verwijder identificerende velden vóór export. | Voorstel |

## Technische verbeteringen in volgorde van nut

1. **Voorkom onnodige gegevensaanvragen.** Sessie B bevatte 4.042 fouten met code 25 op de PMDG-aanvraag, naast 4.042 reguliere vluchtmetingen. In 36.232 van 36.233 standaard AP-metingen was de 787-bron herkend. De lokale C#-wijziging vraagt de NG3-telemetrie alleen op zodra de titel een mogelijke 737 aanduidt, beëindigt dat abonnement na een toestelwissel en wist oude terugmelding. Alleen een 737-titel is nog onvoldoende om de PMDG-adapter te activeren. Een 737 van een andere fabrikant kan het verzoek nog afwijzen. De bron is [RequestClientData](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simconnect/api-reference/events-and-data/simconnect_requestclientdata/). Het effect is nog niet live gemeten.
2. **Maak het verlies van verbinding voorspelbaar.** Controleer voor hervatting de identiteit, nieuwe beweging, eigen vliegtuig, simrate, actieve modi en bevestigde selectoren. Cancel resume en Escape hebben voorrang. Test zeker ook een pauze, een update tijdens een onderbreking en twee identieke pilootnamen.
3. **Scheid de tijdschalen.** Behoud de rustige lijst op 1 Hz. Werk het instrument alleen bij wanneer dat zichtbaar is. Meet de leeftijd van data apart van de ping. De huidige client vraagt eigen gegevens periodiek en aanvullend met losse verzoeken op. Vergelijk met een gedoseerd periodiek abonnement en controleer dubbele tijdstempels, piekbelasting en uitval bij lage framerate. [SimConnect-perioden](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simconnect/api-reference/structures-and-enumerations/simconnect_period/)
4. **Maak automatisch volgen controleerbaar.** Voeg een uitleesstand toe waarin de piloot dezelfde voorstellen ziet maar WingMan geen opdrachten verstuurt. Toon op verzoek het verschil tussen de actuele selector en de voorgestelde instelling. Bewaar een beknopt overzicht na afloop met de tijd binnen de gekozen marges, maximale afwijking en oorzaak van onderbrekingen.
5. **Beperk de loglast.** In sessie B namen eigen positie en AP-telemetrie samen 30.716.987 van 62.870.071 bytes in beslag. De huidige logger schrijft elke regel direct weg. Behoud altijd gebeurtenissen zoals stoppen, hervatten en geweigerde commando’s. Vergelijk een korte geheugenbuffer met een uitgebreide diagnosemodus. Wijzig bewaartermijnen pas na een expliciete keuze. Er zijn geen bestaande logboeken verwijderd.
6. **Kies per vlucht hoe je vliegt.** Bied later een afzonderlijke routevolgmodus voor een lange air train. Het huidige doel ligt achter de actuele koers van de lead. In een bocht kan het toestel daardoor afsnijden. Een reeks werkelijk gepasseerde punten, geïnterpoleerd op afgelegde afstand, kan de route volgen. Vereis eerst voldoende geldige geschiedenis en breek de lijn bij een teleport of gat in de gegevens. Laat pilots bij een overgang zien welke modus actief is.

## Controle en volgende beslissing

De C#-wijziging voor PMDG is lokaal getest met gesimuleerde aanvragen. De 321 clientcontroles en de Go-relaytests slaagden. Zeven afzonderlijke modeltests behandelen timing, geometrie, offsets, meetvensters, snelheidsafwijkingen en bochtstraal. De browsercontrole in Edge controleert ook kleurmodus, uitlijning, handmatige en automatische smoothing, selectie, wachttijd en het stoppen van hervatten. De proefversie is bekeken op 970, 740, 640, 560 en 390 pixels breed. Het ontwerp moet in WinForms nog apart worden beoordeeld bij 100%, 125% en 150% Windows-schaling.

Het nieuwe uiterlijk en de voorgestelde regelwijzigingen zijn niet in de geïnstalleerde client opgenomen. Eerst de bediening beoordelen. Daarna de nieuwe berekeningen parallel aan de huidige regeling laten meelopen zonder schrijfopdrachten. Vergelijk GS, koers, V/S en voorspelde aankomst met de werkelijk gemeten nadering. Pas daarna is een gecontroleerde volgtest zinvol. Voor deze analyse is geen vliegtuig aangestuurd.

### Lokaal herhalen

Voer deze opdrachten uit vanuit de projectmap. De browsercontrole gebruikt een apart tijdelijk profiel zonder zichtbaar venster. De optionele loganalyse krijgt het pad van één bestaand JSONL-bestand als argument.

```powershell
node design/wingman/preview.cjs
node --test design/wingman/formation.test.cjs
node design/wingman/review.cjs
node design/wingman/smoothing-study.cjs
python design/wingman/replay-motion.py $logbestand
```
