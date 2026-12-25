'use strict';
// UI strings only. Keep the English sources separate from data sent to MSFS
// and the relay. The same catalogue is embedded in the offline preview.
const Languages=(()=>{
  const names={en:'English',nl:'Nederlands',de:'Deutsch',fr:'Français'};
  const flags={
    en:'<path fill="#123572" d="M0 0h60v36H0z"/><path stroke="white" stroke-width="7" d="m0 0 60 36M0 36 60 0"/><path stroke="#cf142b" stroke-width="3" d="m-1 0 30 18m2 0 30 18M1 36l30-18m-2 0L59 0"/><path stroke="white" stroke-width="12" d="M0 18h60M30 0v36"/><path stroke="#cf142b" stroke-width="7" d="M0 18h60M30 0v36"/>',
    nl:'<path fill="#ae1c28" d="M0 0h60v12H0z"/><path fill="#21468b" d="M0 24h60v12H0z"/>',
    de:'<path fill="black" d="M0 0h60v12H0z"/><path fill="#dd0000" d="M0 12h60v12H0z"/><path fill="#ffce00" d="M0 24h60v12H0z"/>',
    fr:'<path fill="#002654" d="M0 0h20v36H0z"/><path fill="#ed2939" d="M40 0h20v36H40z"/>'
  };
  function badge(code){
    return '<svg class="flag" aria-hidden="true" viewBox="0 0 60 36">'+flags[code]+'</svg><span lang="'+code+'">'+names[code]+'</span>';
  }
  const exact=new Map(),templates=[],original=new WeakMap();
  let active='',index=0,save;
  const attributes=['title','aria-label','aria-valuetext','placeholder'];
  const mutedTitles=new WeakMap();
  let tips=true;
  // {} stands for a value inserted by the view, such as a time or a pilot name.
  for(const entry of catalogue().trim().split(/\r?\n/)){
    const row=entry.split('|'),key=row[0];
    if(row.length!==4||row.some(x=>!x||x.split('{}').length!==key.split('{}').length)||exact.has(key))
      throw Error('Invalid language entry '+key);
    exact.set(key,row);
    if(key.includes('{}')){
      const parts=key.split('{}').map(s=>s.replace(/[.*+?^\x24{}()|[\]\\]/g,'\\$&'));
      templates.push({start:key.split('{}')[0],pattern:new RegExp('^'+parts.join('(.+?)')+'$'),row});
    }
  }
  // Specific messages must win over names, e.g. "Circling clockwise ..." before "Circling {}".
  templates.sort((a,b)=>b.start.length-a.start.length || b.row[0].length-a.row[0].length);
  function translate(s){
    if(!index||!s||!/[A-Za-z]/.test(s))return s;
    const value=exact.get(s);
    if(value)return value[index];
    // MSFS panel readback and flight guidance contain several independent lines.
    // Split before matching templates so a wildcard cannot swallow another message.
    if(s.includes('\n'))return s.split(/\r?\n/).map(translate).join('\n');
    if(s.includes('. ') && /\. (?:Holding [0-9]|Right offset resumes |Circle IAS |Your minimum IAS )/.test(s))
      return s.split(/(?<=\.) (?=Holding [0-9]|Right offset resumes |Circle IAS |Your minimum IAS )/).map(translate).join(' ');
    if(s.endsWith(' Click for details.'))return translate(s.slice(0,-' Click for details.'.length))+' '+translate('Click for details.');
    if(s.startsWith('Help · '))return translate('Help')+' · '+translate(s.slice('Help · '.length));
    if(s.startsWith('Commands stopped. ')&&s.endsWith('.'))return translate('Commands stopped.')+' '+translate(s.slice('Commands stopped. '.length,-1))+'.';
    if(s.startsWith('Waiting to resume: '))return translate('Waiting to resume')+' · '+translate(s.slice('Waiting to resume: '.length));
    if(s.startsWith('Continuing with last lead data: '))return translate('Continuing from the last known lead data.')+' '+translate(s.slice('Continuing with last lead data: '.length));
    if(/^(speed|heading|altitude)(, (heading|altitude))+$/.test(s))return s.split(', ').map(translate).join(', ');
    if(s.includes(' Stop following to change mode.'))return s.split(' Stop following to change mode.').map(translate).join(' '+translate('Stop following to change mode.'));
    const message=/^(\d\d:\d\d:\d\d\s{3})(.+?)\s{3}(.+)$/.exec(s);
    if(message)return message[1]+translate(message[2])+'   '+translate(message[3]);
    for(const entry of templates){
      if(!s.startsWith(entry.start)||(s.includes(' · ')&&!entry.start.includes(' · ')))continue;
      const match=entry.pattern.exec(s);
      if(match){
        if(entry.row[0].startsWith('{} command not confirmed')||
          ['Target sample rejected: {}','Connection lost: {}','Update check: {}','{} reached. The lead is still pulling away.','{} did not confirm V/S mode'].includes(entry.row[0]))
          match[1]=translate(match[1]);
        let i=0;return entry.row[index].replace(/\{\}/g,()=>match[++i]);
      }
    }
    for(const separator of [' · ','  '])if(s.includes(separator))
      return s.split(separator).map(translate).join(separator);
    if(s.startsWith('· '))return '· '+translate(s.slice(2));
    return s;
  }
  // Update text nodes in place so changing language preserves keyboard focus,
  // edited values, the selected pilot, and all the existing event handlers.
  function apply(node,attr){
    const value=attr?node.getAttribute(attr):node.data;
    if(!value)return;
    const key=attr||'text',saved=original.get(node),old=saved?.[key];
    const source=old?.shown===value?old.source:value;
    if(attr==='title'&&!tips){
      mutedTitles.set(node,source);
      node.removeAttribute('title');
      return;
    }
    let shown;
    if((node.id==='state'&&attr==='title')||(node.id==='times'&&attr==='title'&&source.includes(' · '))){
      shown=source.split(' · ').map(translate).join(' · ');
    }else if(node.parentElement?.id==='target-detail'||(attr==='title'&&node.classList.contains('target-row'))){
      const cut=source.lastIndexOf(' · ')+3;
      shown=cut>2?source.slice(0,cut)+translate(source.slice(cut)):translate(source);
    }else shown=source.replace(/\S(?:[\s\S]*\S)?/,s=>translate(s));
    if(shown===value)return;
    const cache=saved||{};
    cache[key]={source,shown};
    if(!saved)original.set(node,cache);
    if(attr)node.setAttribute(attr,shown);else node.data=shown;
  }
  function visit(node){
    if(node.nodeType===3){
      const el=node.parentElement;
      if(!el||el.hasAttribute('data-verbatim')||el.closest('script,style,#language,[data-lang],#followers b,.target-row span:nth-child(2)'))return;
      apply(node);return;
    }
    if(node.nodeType!==1||node.matches('script,style,defs,input[type=hidden],#currentLanguage,[data-lang]'))return;
    for(const name of attributes)if(node.hasAttribute(name))apply(node,name);
    for(const child of node.childNodes)visit(child);
  }
  // Only watch new labels and changed tooltips. Never rebuild a live instrument
  // or parse translated values to make a flight decision.
  const watcher=new MutationObserver(records=>{
    for(const change of records){
      if(change.type==='attributes')apply(change.target,change.attributeName);
      else if(change.type==='characterData')visit(change.target);
      else for(const child of change.addedNodes)if(child.isConnected)visit(child);
    }
    watcher.takeRecords();
  });
  function select(code){
    if(!Object.hasOwn(names,code))code='en';
    if(active===code)return;
    watcher.disconnect();
    active=code;index=Object.keys(names).indexOf(code);
    document.documentElement.lang=code;
    $('currentLanguage').innerHTML=badge(code);
    visit(document.documentElement);
    watch();
  }
  function watch(){
    if(index||!tips)watcher.observe(document.documentElement,{subtree:true,childList:true,characterData:!!index,attributeFilter:index?attributes:['title']});
  }
  function setTips(on){
    if(on===tips)return;
    watcher.disconnect();
    tips=on;
    for(const node of document.querySelectorAll('body *')){
      if(on&&mutedTitles.has(node)){
        node.setAttribute('title',mutedTitles.get(node));
        mutedTitles.delete(node);
      }
      if(node.hasAttribute('title'))apply(node,'title');
    }
    watch();
  }
  function init(persist){
    let initial='en';
    if(!persist)try{initial=localStorage.getItem('WingMan.preview.language')||'en'}catch{}
    select(initial);
    save=persist||(code=>{try{localStorage.setItem('WingMan.preview.language',code)}catch{}});
    $('language').onclick=()=>{
      show('Language',Object.keys(names).map(code=>
        '<button type="button" class="choice langChoice" data-lang="'+code+'" aria-pressed="'+(code===active)+'">'+badge(code)+
        (code===active?'<b aria-hidden="true">✓</b>':'')+'</button>').join(''));
      for(const button of $('body').querySelectorAll('[data-lang]'))button.onclick=()=>{
        close();select(button.dataset.lang);save(active);$('language').focus();
      };
      $('body').querySelector('[aria-pressed=true]').focus();
    };
  }
  return {init,select,translate,setTips};
  // English | Nederlands | Deutsch | Français
  function catalogue(){return `
Autothrottle arm state unavailable. Check the aircraft switches.|Stand van A/T ARM onbekend. Controleer de schakelaar in de cockpit.|Stellung von A/T ARM unbekannt. Prüfe den Schalter im Cockpit.|État de A/T ARM inconnu. Vérifiez le sélecteur dans le cockpit.
Autothrottle armed.|A/T staat op ARM.|A/T steht auf ARM.|A/T est sur ARM.
Simulator does not report autothrottle armed. Check the aircraft switches.|MSFS bevestigt A/T ARM niet. Controleer de schakelaar in de cockpit.|MSFS bestätigt A/T ARM nicht. Prüfe den Schalter im Cockpit.|MSFS ne confirme pas A/T ARM. Vérifiez le sélecteur dans le cockpit.
Autothrottle is not armed.|A/T staat niet op ARM.|A/T steht nicht auf ARM.|A/T n’est pas sur ARM.
The flashing red label shows the next cockpit step. Green means confirmed. Auto means WingMan is handling it.|Rood knippert als je zelf iets moet doen. Groen betekent bevestigd. Bij Auto regelt WingMan het.|Rot blinkt, wenn du etwas tun musst. Grün bedeutet bestätigt. Bei Auto übernimmt WingMan.|Le rouge clignote si vous devez agir. Le vert confirme le réglage. En mode Auto, WingMan s’en charge.
On the 737, V/S can switch off as you reach the selected altitude. Check the flight modes on the primary flight display before pressing V/S.|In de 737 kan V/S uitgaan als je de ingestelde hoogte nadert. Kijk eerst op je hoofdscherm (PFD) welke vluchtmodus actief is.|In der 737 kann V/S beim Erreichen der gewählten Höhe ausgehen. Prüfe vor dem Drücken von V/S den aktiven Modus auf dem PFD.|Sur le 737, V/S peut se désactiver près de l’altitude choisie. Vérifiez le mode actif sur le PFD avant d’appuyer sur V/S.
PMDG 737 · Cockpit controls|PMDG 737 · Bediening|PMDG 737 · Bedienung|PMDG 737 · Commandes
With VNAV active and the speed window blank, press SPD INTV to show the speed. Before leaving LNAV, set HDG to your current heading, then press HDG SEL.|Is VNAV actief en het snelheidsvenster leeg? Druk op SPD INTV. Wil je LNAV verlaten? Zet HDG eerst op je huidige koers en druk dan op HDG SEL.|Ist VNAV aktiv und das Geschwindigkeitsfenster leer? Drücke SPD INTV. Stelle vor dem Verlassen von LNAV mit HDG den aktuellen Steuerkurs ein und drücke dann HDG SEL.|Si VNAV est actif et que la vitesse ne s’affiche pas, appuyez sur SPD INTV. Pour quitter LNAV, réglez HDG sur votre cap actuel, puis appuyez sur HDG SEL.
Holding {} ft above the lead's ground; follow resumes above {} ft AGL.|Je cirkelt {} ft boven de grond onder de leider. Je volgt weer boven {} ft AGL.|Du kreist {} ft über dem Gelände unter dem Leader. Über {} ft AGL folgst du wieder.|Vous tournez à {} ft au-dessus du sol sous le leader. Le suivi reprend au-dessus de {} ft AGL.
Following requires true airspeed above 50 kt (currently {} kt)|Volgen kan boven 50 kt TAS. Nu {} kt.|Zum Folgen sind mehr als 50 kt TAS nötig. Aktuell {} kt.|Le suivi exige plus de 50 kt TAS. Vitesse actuelle de {} kt.
MSFS air pressure is outside the usable range|MSFS geeft een ongeldige luchtdruk door|MSFS meldet einen ungültigen Luftdruck|Pression atmosphérique MSFS incorrecte
MSFS air temperature is outside the usable range|MSFS geeft een ongeldige temperatuur door|MSFS meldet eine ungültige Lufttemperatur|Température de l’air MSFS incorrecte
MSFS Mach speed is outside the usable range|MSFS geeft een ongeldig Machgetal door|MSFS meldet eine ungültige Machzahl|Nombre de Mach MSFS incorrect
Waiting for valid true airspeed from MSFS|Wacht op TAS|Warte auf TAS|En attente de TAS
Waiting for valid true heading from MSFS|Wacht op ware koers|Warte auf rechtweisenden Kurs|En attente du cap vrai
Waiting for valid magnetic heading from MSFS|Wacht op magnetische koers|Warte auf Magnetkurs|En attente du cap magnétique
Waiting for valid indicated altitude from MSFS|Wacht op hoogtemeter|Warte auf Höhenmesser|En attente de l’altimètre
Waiting for valid air pressure from MSFS|Wacht op luchtdruk|Warte auf Luftdruck|En attente de la pression
Waiting for valid air temperature from MSFS|Wacht op luchttemperatuur|Warte auf Lufttemperatur|En attente de la température
Waiting for valid Mach speed from MSFS|Wacht op Machgetal|Warte auf Machzahl|En attente du nombre de Mach
Waiting for valid flap position from MSFS|Wacht op klepstand|Warte auf Klappenstellung|En attente des volets
Waiting for valid gear position from MSFS|Wacht op stand landingsgestel|Warte auf Fahrwerksposition|En attente du train
Waiting for valid simulation rate from MSFS|Wacht op simulatiesnelheid|Warte auf Simulationsrate|En attente de la vitesse de simulation
Waiting for valid stall speed from MSFS|Wacht op overtreksnelheid|Warte auf Überziehgeschwindigkeit|En attente de la vitesse de décrochage
Measured IAS is below the clean design-speed reference ({} kt).|IAS ligt onder de referentie met ingetrokken kleppen ({} kt).|Die IAS liegt unter dem Referenzwert mit eingefahrenen Klappen ({} kt).|L’IAS est sous la référence volets rentrés ({} kt).
Please use a shorter pilot name (64 UTF-8 bytes maximum).|Kies een kortere pilootnaam (maximaal 64 bytes in UTF-8).|Wähle einen kürzeren Pilotennamen (höchstens 64 UTF-8-Bytes).|Choisissez un nom de pilote plus court (64 octets UTF-8 maximum).
Enter a pilot name of up to 64 UTF-8 bytes.|Vul een pilootnaam in van maximaal 64 bytes in UTF-8.|Gib einen Pilotennamen mit maximal 64 UTF-8-Bytes ein.|Saisissez un nom de pilote de 64 octets UTF-8 maximum.
Cannot form a follow loop|Jullie kunnen elkaar niet tegelijk volgen|Ihr könnt euch nicht gegenseitig folgen|Vous ne pouvez pas vous suivre mutuellement
Check the PMDG CMD disengage bar and SDK|Controleer de CMD-hendel en gegevensdeling van PMDG|Prüfe den CMD-Trennbügel und die Datenfreigabe von PMDG|Vérifiez la barre de déconnexion CMD et le partage de données PMDG
MSFS aircraft updates are delayed. Listed positions may be out of date.|Verkeersgegevens vertraagd. De posities in de lijst kunnen verouderd zijn.|Verkehrsdaten verzögert. Die Positionen in der Liste können veraltet sein.|Données de trafic retardées. Les positions affichées peuvent être anciennes.
Telemetry expired or clock changed; reconnect|Gegevens verouderd of klok gewijzigd. Verbind opnieuw.|Daten veraltet oder Uhr geändert. Verbinde dich erneut.|Données périmées ou horloge modifiée. Reconnectez-vous.
Relay clock changed|Serverklok gewijzigd|Serverzeit geändert|Horloge du serveur modifiée
Disconnected|Verbinding verbroken|Getrennt|Déconnecté
Simulator closed|Simulator afgesloten|Simulator geschlossen|Simulateur fermé
Simulator paused|Simulator gepauzeerd|Simulator pausiert|Simulateur en pause
Simulation stopped|Simulatie gestopt|Simulation beendet|Simulation arrêtée
Connection timed out|Verbinding verlopen|Zeitüberschreitung der Verbindung|Délai de connexion dépassé
MSFS did not return a position|MSFS geeft geen positie door|MSFS meldet keine Position|MSFS n’a pas transmis de position
SimConnect download failed; retrying in five minutes.|Download van SimConnect mislukt. Nieuwe poging over vijf minuten.|SimConnect-Download fehlgeschlagen. Neuer Versuch in fünf Minuten.|Échec du téléchargement de SimConnect. Nouvel essai dans cinq minutes.
Scan again|Opnieuw zoeken|Erneut suchen|Nouvelle recherche
Operation|Actie|Aktion|Action
Interface|Bediening|Oberfläche|Interface
Cockpit|Cockpit|Cockpit|Cockpit
Towbar|Sleepstang|Schleppstange|Barre de remorquage
Going online...|Verbinden…|Verbindung wird hergestellt…|Connexion en cours…
Connecting...|Verbinding maken…|Verbindung wird hergestellt…|Connexion en cours…
Target changed|Andere leider gekozen|Leader gewechselt|Changement de leader
Target sample rejected: {}|Positiemeting afgewezen · {}|Positionsmessung verworfen · {}|Mesure de position rejetée · {}
different name|andere naam|anderer Name|nom différent
invalid position|ongeldige positie|ungültige Position|position incorrecte
non-increasing timestamp|tijdstip loopt niet op|Zeitstempel steigt nicht|horodatage non croissant
confirming route after a short gap|route controleren na korte onderbreking|Route nach kurzer Unterbrechung prüfen|vérification de la route après une brève interruption
implausible horizontal jump|onverwachte positiesprong|unplausibler Positionssprung|saut de position improbable
implausible vertical jump|onverwachte hoogtesprong|unplausibler Höhensprung|saut d’altitude improbable
multiplayer position frozen|positie van medespeler staat stil|Position des Mitspielers eingefroren|position du joueur figée
multiplayer position moved backwards|positie van medespeler sprong terug|Position des Mitspielers sprang zurück|position du joueur revenue en arrière
multiplayer position correction|positie van medespeler gecorrigeerd|Position des Mitspielers korrigiert|position du joueur corrigée
target identity changed; reconnect to reacquire|andere piloot herkend. Verbind opnieuw.|anderer Pilot erkannt. Verbinde dich erneut.|autre pilote détecté. Reconnectez-vous.
Language|Taal|Sprache|Langue
Maximum IAS|Maximale IAS|Maximale IAS|IAS maximale
Automatic shows the current speed limits. Manual shows your saved limits for this aircraft type.|Hier zie je de actuele grenzen. Met Eigen maximum zie je de opgeslagen grenzen voor dit toesteltype.|Automatisch siehst du die aktuellen Grenzen. Manuell siehst du deine gespeicherten Grenzen für diesen Flugzeugtyp.|En automatique, les limites actuelles s’affichent. En manuel, vous voyez vos limites pour ce type d’avion.
With Manual maximum off, IAS and Mach show the limits from MSFS. As you climb, the Mach limit can lower the maximum IAS. A dash means no reading.|Als Eigen maximum uitstaat, zie je de grenzen van MSFS. Bij het stijgen kan de Mach-limiet de maximale IAS verlagen. Een streepje betekent dat de meting ontbreekt.|Ist das manuelle Maximum aus, siehst du die Grenzen von MSFS. Im Steigflug kann die Machgrenze die maximale IAS senken. Ein Strich bedeutet, dass der Messwert fehlt.|Si le maximum manuel est désactivé, les limites de MSFS s’affichent. En montée, la limite de Mach peut réduire l’IAS maximale. Un tiret indique une valeur indisponible.
WingMan stays 3 kt below the IAS limit and 0.01 below the Mach limit. The lower speed applies. The heading above shows the active limit.|WingMan houdt 3 kt onder de IAS-grens en 0,01 onder de Mach-grens aan. De laagste snelheid geldt. Bovenaan zie je de actieve limiet.|WingMan bleibt 3 kt unter der IAS-Grenze und 0,01 unter der Machgrenze. Der niedrigere Wert gilt. Oben siehst du die aktive Grenze.|WingMan garde une marge de 3 kt en IAS et de 0,01 en Mach. La vitesse la plus basse s’applique. La limite active figure en haut.
Turn on Manual maximum to set both limits separately. WingMan remembers them for this aircraft type. If MSFS provides neither limit, these values are the fallback.|Zet Eigen maximum aan om beide grenzen apart in te stellen. WingMan onthoudt ze per toesteltype en gebruikt ze ook als MSFS geen van beide grenzen doorgeeft.|Aktiviere das manuelle Maximum, um beide Grenzen getrennt einzustellen. WingMan speichert sie je Flugzeugtyp und verwendet sie auch, wenn MSFS keine der beiden Grenzen meldet.|Activez le maximum manuel pour régler les deux limites séparément. WingMan les mémorise par type d’avion et les utilise aussi si MSFS ne fournit aucune limite.
Tips & info|Tips en info|Tipps und Info|Astuces et infos
Simulation rate|Simulatiesnelheid|Simulationsrate|Vitesse de simulation
Let WingMan adjust your climb or descent to reach the selected height.|Laat WingMan je stijg- of daalsnelheid aanpassen om de gekozen hoogte te bereiken.|WingMan passt die Steig- oder Sinkrate an die gewählte Höhe an.|WingMan règle la vitesse de montée ou de descente pour atteindre l’altitude choisie.
Limit how fast you climb or descend, in feet per minute.|Begrens hoe snel je stijgt of daalt, in voet per minuut.|Begrenze die Steig- und Sinkrate in Fuß pro Minute.|Limitez la vitesse de montée et de descente en pieds par minute.
WingMan can engage AP, arm A/T and select V/S. On the PMDG 737, Speed also enables automatic speedbrakes. Move the lever to take over.|WingMan kan AP, A/T en V/S inschakelen. Op de PMDG 737 regelt Snelheid ook de speedbrakes. Beweeg de hendel om over te nemen.|WingMan kann AP, A/T und V/S aktivieren. Bei der PMDG 737 regelt Tempo auch die Störklappen. Bewege den Hebel, um zu übernehmen.|WingMan peut activer AP, A/T et V/S. Sur le PMDG 737, Vitesse gère aussi les aérofreins. Bougez le levier pour reprendre la main.
Check speedbrakes|Controleer speedbrakes|Störklappen prüfen|Vérifiez les aérofreins
Speedbrakes 50%|Speedbrakes 50%|Störklappen 50%|Aérofreins 50%
Speedbrakes FLT DET|Speedbrakes FLT DET|Störklappen FLT DET|Aérofreins FLT DET
Slowing descent|Daling afvlakken|Sinkrate reduzieren|Descente ralentie
Set the lowest indicated speed WingMan may request. Choose a value for your aircraft.|Stel de laagste aangewezen snelheid in die WingMan mag vragen. Kies een waarde die bij je toestel past.|Lege die kleinste angezeigte Geschwindigkeit fest, die WingMan anfordern darf. Wähle sie passend zum Flugzeug.|Réglez la vitesse indiquée minimale que WingMan peut demander. Adaptez-la à votre avion.
Use your own speed limits instead of the limit reported by MSFS.|Gebruik je eigen snelheidsgrenzen in plaats van de limiet van MSFS.|Verwende eigene Geschwindigkeitsgrenzen anstelle des MSFS-Limits.|Utilisez vos propres limites de vitesse à la place de celle de MSFS.
WingMan uses the lower of the two limits at your current altitude.|WingMan gebruikt de laagste van de twee grenzen op je huidige hoogte.|WingMan verwendet auf deiner aktuellen Höhe den niedrigeren der beiden Grenzwerte.|WingMan utilise la plus basse des deux limites à votre altitude actuelle.
Set the highest altitude WingMan may request. A lower aircraft limit still applies.|Stel de hoogste hoogte in die WingMan mag vragen. Een lagere toestellimiet blijft gelden.|Lege die größte Höhe fest, die WingMan anfordern darf. Eine niedrigere Flugzeuggrenze bleibt gültig.|Réglez l’altitude maximale que WingMan peut demander. Si la limite de l’avion est plus basse, elle reste prioritaire.
Circle when the lead is low. Resume following when the lead climbs clear of the threshold.|Cirkel als de leider laag vliegt. Hervat het volgen zodra de leider voldoende is gestegen.|Kreise bei geringer Höhe des Leaders. Folge wieder, sobald er hoch genug gestiegen ist.|Volez en cercle si le leader est bas. Reprenez le suivi lorsqu’il est remonté suffisamment.
Use the lead’s height above the ground below it. Following can resume 100 ft above this setting.|Gebruik de hoogte van de leider boven het terrein onder hem. Volgen kan 100 ft boven deze grens hervatten.|Es gilt die Höhe des Leaders über dem Boden unter ihm. Der Folgeflug kann 100 ft über diesem Wert weitergehen.|La hauteur du leader est mesurée par rapport au sol sous son avion. Le suivi peut reprendre 100 ft au-dessus de ce seuil.
Choose your indicated speed while circling. Speed limits still apply.|Kies je aangewezen snelheid tijdens het cirkelen. De snelheidsgrenzen blijven gelden.|Wähle die angezeigte Geschwindigkeit beim Kreisen. Die Geschwindigkeitsgrenzen gelten weiterhin.|Choisissez votre vitesse indiquée en cercle. Les limites de vitesse restent actives.
Change the language now. WingMan remembers it on this PC.|Wijzig de taal direct. WingMan onthoudt de keuze op deze pc.|Ändere die Sprache sofort. WingMan merkt sie sich auf diesem PC.|Changez la langue immédiatement. WingMan la mémorise sur ce PC.
A new update starts after 60 seconds. Choose Update now or Skip for now during the countdown.|Een update start na 60 seconden. Tijdens het aftellen kun je direct bijwerken of de update overslaan.|Ein Update startet nach 60 Sekunden. Während des Countdowns kannst du sofort aktualisieren oder das Update überspringen.|La mise à jour démarre après 60 secondes. Pendant le décompte, vous pouvez la lancer immédiatement ou la reporter.
Show tooltips and info buttons. You can always open Help with F1.|Toon tooltips en infoknoppen. Met F1 kun je altijd de hulp openen.|Zeige Kurzinfos und Infotasten. Mit F1 öffnest du jederzeit die Hilfe.|Affichez les infobulles et les boutons d’aide. La touche F1 ouvre toujours l’aide.
Check now, even when automatic updates are off.|Zoek nu naar updates, ook als automatisch bijwerken uitstaat.|Suche jetzt nach Updates, auch wenn automatische Updates aus sind.|Vérifiez maintenant, même si les mises à jour automatiques sont désactivées.
Refresh nearby aircraft now. WingMan also scans automatically.|Ververs de lijst met toestellen in de buurt. WingMan zoekt ook automatisch.|Aktualisiere die Liste der Flugzeuge in der Nähe. WingMan sucht auch automatisch.|Actualisez la liste des avions proches. WingMan les recherche aussi automatiquement.
Check how many aircraft WingMan sees and how much of the route it has recorded.|Bekijk hoeveel toestellen WingMan ziet en hoeveel van de route is vastgelegd.|Prüfe, wie viele Flugzeuge WingMan sieht und wie viel der Route erfasst wurde.|Vérifiez le nombre d’avions détectés et la longueur de la route enregistrée.
Choose SimConnect.dll manually if WingMan cannot find it.|Kies SimConnect.dll zelf als WingMan het bestand niet kan vinden.|Wähle SimConnect.dll manuell, falls WingMan die Datei nicht findet.|Choisissez SimConnect.dll manuellement si WingMan ne le trouve pas.
Your name is visible while connected. Turn this on to share your aircraft and let others follow you. When off, only the relay receives your position.|Je naam is zichtbaar zolang je verbonden bent. Zet dit aan om je toestel te delen en anderen je te laten volgen. Als dit uitstaat, krijgt alleen de server je positie.|Solange du verbunden bist, ist dein Name sichtbar. Aktiviere diese Option, damit andere dein Flugzeug sehen und dir folgen können. Sonst erhält nur der Server deine Position.|Votre nom reste visible tant que vous êtes connecté. Activez cette option pour montrer votre avion et permettre aux autres de vous suivre. Sinon, seul le serveur reçoit votre position.
Resume following the same pilot when fresh flight data returns. A manual stop stays in effect.|Hervat het volgen van dezelfde piloot zodra er weer actuele gegevens zijn. Als je zelf stopt, blijft volgen uit.|Folge demselben Piloten wieder, sobald aktuelle Daten vorliegen. Ein manueller Stopp bleibt wirksam.|Reprenez le suivi du même pilote dès le retour des données. Un arrêt manuel reste en vigueur.
Set the distance behind the lead in nautical miles. In Route mode the distance follows the turns.|Stel de afstand achter de leider in zeemijlen in. In de routemodus telt de afstand door de bochten mee.|Lege den Abstand zum Leader in Seemeilen fest. Im Routenmodus wird er entlang der Kurven gemessen.|Réglez la distance derrière le leader en milles marins. En mode Route, elle est mesurée le long des virages.
Adjust speed to reach and keep your chosen position.|Pas de snelheid aan om je gekozen positie te bereiken en vast te houden.|Passe die Geschwindigkeit an, um deine gewünschte Position zu erreichen und zu halten.|Adaptez la vitesse pour rejoindre et garder la position choisie.
Adjust magnetic heading to fly towards your chosen position.|Pas de magnetische koers aan om naar je gekozen positie te vliegen.|Passe den magnetischen Kurs an, um zur gewählten Position zu fliegen.|Ajustez le cap magnétique pour rejoindre la position choisie.
Match the lead’s height plus the offset you set with the vertical slider.|Volg de hoogte van de leider met het hoogteverschil van de verticale schuif.|Folge der Höhe des Leaders mit dem am senkrechten Regler eingestellten Versatz.|Suivez l’altitude du leader avec le décalage choisi sur le curseur vertical.
Choose light or dark colours, or follow Windows automatically.|Kies licht of donker of volg automatisch de Windows-instelling.|Wähle hell, dunkel oder automatisch die Windows-Einstellung.|Choisissez le thème clair ou sombre, ou suivez automatiquement Windows.
Review messages from this session.|Lees de meldingen uit deze sessie terug.|Lies die Meldungen dieser Sitzung nach.|Consultez les messages de cette session.
Keep WingMan visible over other windows.|Houd WingMan boven andere vensters.|Halte WingMan über anderen Fenstern sichtbar.|Gardez WingMan au-dessus des autres fenêtres.
Switch between the full window and a small strip of flight information.|Wissel tussen het volledige venster en een smalle balk met vluchtgegevens.|Wechsle zwischen dem ganzen Fenster und einer schmalen Leiste mit Flugdaten.|Passez de la fenêtre complète à une petite barre de données de vol.
Show or hide the list without closing your settings.|Toon of verberg de lijst zonder je instellingen te sluiten.|Blende die Liste ein oder aus. Die Einstellungen bleiben geöffnet.|Affichez ou masquez la liste sans fermer vos réglages.
Use the star to keep this WingMan pilot at the top of the list.|Zet deze WingMan-piloot met de ster bovenaan de lijst.|Markiere diesen WingMan-Piloten mit dem Stern, damit er oben in der Liste steht.|Utilisez l’étoile pour placer ce pilote WingMan en haut de la liste.
Use the arrow keys for small changes. Press 0 to centre the slider.|Gebruik de pijltjestoetsen voor kleine stappen. Druk op 0 om de schuif te centreren.|Nutze die Pfeiltasten für kleine Schritte. Mit 0 zentrierst du den Regler.|Utilisez les flèches pour de petits ajustements. Appuyez sur 0 pour centrer le curseur.
Start or stop guidance for the selected pilot. In Read only, you fly.|Start of stop het volgen van de gekozen piloot. Bij Alleen lezen vlieg je zelf.|Starte oder stoppe den Folgeflug. Im Modus Nur lesen fliegst du selbst.|Démarrez ou arrêtez le suivi du pilote choisi. En lecture seule, vous pilotez.
Choose which MSFS aircraft appear. WingMan pilots stay on the list.|Kies welke MSFS-toestellen je ziet. WingMan-piloten blijven in de lijst.|Wähle, welche MSFS-Flugzeuge erscheinen. WingMan-Piloten bleiben in der Liste.|Choisissez les avions MSFS à afficher. Les pilotes WingMan restent dans la liste.
Open or close flight controls, speed limits and app preferences.|Toon of verberg de besturing, snelheidsgrenzen en appinstellingen.|Blende Flugsteuerung, Geschwindigkeitsgrenzen und App-Einstellungen ein oder aus.|Affichez ou masquez les commandes de vol, les limites de vitesse et les préférences.
Skip this version for the rest of this session.|Sla deze versie voor de rest van deze sessie over.|Überspringe diese Version für den Rest der Sitzung.|Ignorez cette version pour le reste de la session.
Download the update now and restart WingMan when it is ready.|Download de update nu en herstart WingMan zodra die klaar is.|Lade das Update jetzt herunter und starte WingMan danach neu.|Téléchargez la mise à jour et redémarrez WingMan dès qu’elle est prête.
WingMan · Formation preview|WingMan · Voorbeeld van formatievlucht|WingMan · Formationsvorschau|WingMan · Aperçu du vol en formation
Preview|Voorbeeld|Vorschau|Aperçu
Sample data|Voorbeeldgegevens|Beispieldaten|Données fictives
Offline|Offline|Offline|Hors ligne
Scenario|Scenario|Szenario|Scénario
Closing in|Inlopen|Aufholen|Rapprochement
In formation|In formatie|In Formation|En formation
Ahead of lead|Voor de leider|Voraus|Devant le leader
Lead pulling away|Leider loopt uit|Abstand wächst|Le leader s’éloigne
Signal lost|Signaal weg|Signal verloren|Signal perdu
Climb limited|Klim begrensd|Steigflug begrenzt|Montée limitée
Circling|Cirkelen|Kreisen|Vol en cercle
Turning|Bocht|Kurve|Virage
Before takeoff|Voor vertrek|Vor dem Start|Avant décollage
Irregular timing|Onregelmatige timing|Unregelmäßige Daten|Données irrégulières
Speed conflict|Snelheidsconflict|Geschwindigkeitskonflikt|Conflit de vitesse
Catch up at 2×|Inhalen op 2×|Aufholen mit 2×|Rattrapage à 2×
Follow route|Route volgen|Route folgen|Suivre la route
Restore signal|Signaal terug|Signal wiederherstellen|Rétablir le signal
Reset|Herstel|Zurücksetzen|Réinitialiser
Edit pilot name|Pilootnaam wijzigen|Pilotennamen ändern|Modifier le nom du pilote
Pilot name|Pilootnaam|Pilotenname|Nom du pilote
Renaming stops following and reconnects the relay.|Een nieuwe naam stopt het volgen. WingMan maakt opnieuw verbinding.|Beim Umbenennen endet der Folgeflug. WingMan verbindet sich neu.|Changer de nom arrête le suivi. WingMan se reconnecte.
Save|Opslaan|Speichern|Enregistrer
Flight analysis|Vluchtanalyse|Fluganalyse|Analyse du vol
Session messages|Meldingen van deze sessie|Meldungen dieser Sitzung|Messages de cette session
Messages|Meldingen|Meldungen|Messages
No messages this session.|Geen meldingen deze sessie.|Keine Meldungen in dieser Sitzung.|Aucun message pour cette session.
Appearance|Weergave|Darstellung|Apparence
System|Systeem|System|Système
Dark|Donker|Dunkel|Sombre
Light|Licht|Hell|Clair
Keep on top|Altijd op voorgrond|Immer im Vordergrund|Toujours au premier plan
Keep on top (simulated)|Op voorgrond (voorbeeld)|Im Vordergrund (Vorschau)|Au premier plan (aperçu)
Compact view|Compacte weergave|Kompaktansicht|Vue compacte
Compact|Compact|Kompakt|Compact
Expand|Uitklappen|Erweitern|Agrandir
Expand window|Venster uitklappen|Fenster erweitern|Agrandir la fenêtre
Followable|Volgbaar|Mir folgen lassen|Suivi autorisé
Following you|Volgen jou|Folgen dir|Vous suivent
No followers|Geen volgers|Niemand folgt dir|Personne ne vous suit
Only your name is visible to other pilots.|Andere piloten zien alleen je naam.|Andere Piloten sehen nur deinen Namen.|Les autres pilotes ne voient que votre nom.
Hide list|Lijst verbergen|Liste ausblenden|Masquer la liste
Show list|Lijst tonen|Liste anzeigen|Afficher la liste
Nearby aircraft|In de buurt|In der Nähe|Avions proches
Pilots & traffic|Piloten & verkeer|Piloten & Verkehr|Pilotes et trafic
Sort by pilot name or distance|Sorteer op naam of afstand|Nach Name oder Entfernung sortieren|Trier par nom ou distance
Range ↑|Afstand ↑|Abstand ↑|Distance ↑
Name ↑|Naam ↑|Name ↑|Nom ↑
WingMan pilots are always included|Je ziet altijd WingMan-piloten|WingMan-Piloten sind immer sichtbar|Les pilotes WingMan restent visibles
WingMan only|Alleen WingMan|Nur WingMan|WingMan uniquement
WingMan & followable MSFS aircraft|WingMan en volgbare MSFS-toestellen|WingMan und MSFS-Flugzeuge, denen du folgen kannst|WingMan et avions MSFS que vous pouvez suivre
WingMan & all MSFS contacts|WingMan en alle MSFS-toestellen|WingMan und alle MSFS-Flugzeuge|WingMan et tous les avions MSFS
+ Live MSFS|+ Live MSFS|+ Live MSFS|+ MSFS live
+ All MSFS|+ Alle MSFS|+ Alle MSFS|+ Tout MSFS
Add to favourites|Toevoegen aan favorieten|Zu Favoriten hinzufügen|Ajouter aux favoris
Remove from favourites|Uit favorieten verwijderen|Aus Favoriten entfernen|Retirer des favoris
Favourite pilot|Favoriete piloot|Favorit|Pilote favori
Name only|Alleen naam|Nur Name|Nom seul
Name without a position|Naam zonder positie|Name ohne Position|Nom sans position
No position|Geen positie|Keine Position|Sans position
Select a lead|Kies een leider|Führungsflugzeug wählen|Choisissez un leader
Formation presets|Vaste formaties|Formationsvorlagen|Formations prédéfinies
Formation|Formatie|Formation|Formation
Keep your place as the other pilot turns.|Blijf op je plek als de ander draait.|Halte deinen Platz in der Kurve.|Gardez votre place dans les virages.
Follow the same turns. Behind sets the distance along the route. Height follows the other pilot’s current height.|Vlieg dezelfde bochten. Achter bepaalt de afstand langs de route. De hoogte volgt de huidige hoogte van de ander.|Fliege dieselben Kurven. Hinten bestimmt den Abstand auf der Route. Maßgeblich ist die aktuelle Höhe des anderen Piloten.|Suivez les mêmes virages. Recul règle la distance sur la route. L’altitude dépend de l’altitude actuelle du leader.
Stop following to change mode.|Stop het volgen om te wisselen.|Beende den Folgeflug, um zu wechseln.|Arrêtez le suivi pour changer de mode.
Behind · Lateral · Height. Changes take effect immediately.|Achter · Opzij · Hoogte. Wijzigingen gelden meteen.|Hinten · Seitlich · Höhe. Änderungen gelten sofort.|Recul · Décalage · Hauteur. Effet immédiat.
Trail|Achter elkaar|Hintereinander|En file
Left echelon|Schuin linksachter|Links gestaffelt|Échelon gauche
Right echelon|Schuin rechtsachter|Rechts gestaffelt|Échelon droit
Left abeam|Links ernaast|Links daneben|À gauche
Right abeam|Rechts ernaast|Rechts daneben|À droite
Air train|Treintje|Flugzeugkette|En convoi
My formation|Mijn formatie|Meine Formation|Ma formation
Remember this position|Positie onthouden|Position speichern|Mémoriser cette position
North up or your own ground track up|Noord boven of je vliegrichting boven|Norden oder eigene Flugrichtung oben|Nord ou sens du vol en haut
Track ↑|Koers ↑|Kurs ↑|Route ↑
Lead centered, with your current and requested positions|Leider in het midden, met je huidige en gewenste positie|Führungsflugzeug in der Mitte, mit Ist- und Sollposition|Leader au centre, avec vos positions actuelle et souhaitée
Recorded lead track|Opgenomen route van de leider|Aufgezeichnete Flugroute|Trajectoire enregistrée du leader
Your relative position in 10 s|Je relatieve positie over 10 s|Deine relative Position in 10 s|Votre position relative dans 10 s
Outer ring radius. Inner ring is half this distance.|Straal van de buitenring. De binnenring ligt op de helft.|Radius des Außenrings. Der Innenring liegt auf halber Strecke.|Rayon du cercle extérieur. Le cercle intérieur indique la moitié.
Left or right of lead|Links of rechts van de leider|Links oder rechts vom Führungsflugzeug|À gauche ou à droite du leader
Below or above lead|Onder of boven de leider|Unter oder über dem Führungsflugzeug|Au-dessous ou au-dessus du leader
Lead|Leider|Leader|Leader
You|Jij|Du|Vous
Slot|Doel|Ziel|Cible
Route|Route|Route|Route
Orbit|Cirkel|Kreis|Cercle
Range|Afstand|Abstand|Distance
Slot ETA|Tijd tot doel|Zeit zum Ziel|Temps restant
Inspect timing, airspeed and altitude|Bekijk tijd, snelheid en hoogte|Zeit, Fahrt und Höhe ansehen|Voir le temps, la vitesse et l’altitude
Explain this ETA|Uitleg van de aankomsttijd|Ankunftszeit erklären|Expliquer le temps restant
Position|Positie|Position|Position
Height|Hoogte|Höhe|Hauteur
Ahead|Voor|Voraus|Devant
Behind|Achter|Hinten|Recul
Radius|Straal|Radius|Rayon
Left of lead|Links van leider|Links vom Leader|À gauche
Right of lead|Rechts van leider|Rechts vom Leader|À droite
On track|Op koerslijn|Auf Kurslinie|Dans l’axe
Below lead|Lager dan leider|Unter Leader|Plus bas
Above lead|Hoger dan leider|Über Leader|Plus haut
Level|Even hoog|Gleiche Höhe|Même altitude
Speed|Snelheid|Tempo|Vitesse
Heading|Koers|Kurs|Cap
Altitude|Hoogte|Höhe|Altitude
Follow user|Volgen|Folgen|Suivre
Stop following|Volgen stoppen|Folgen beenden|Arrêter le suivi
Preview flight|Vlucht bekijken|Flugvorschau|Aperçu du vol
Stop preview|Voorbeeld sluiten|Vorschau beenden|Fermer l’aperçu
Start circling|Cirkelen|Kreisen starten|Décrire un cercle
Cancel|Annuleren|Abbrechen|Annuler
Cancel resume|Hervatten stoppen|Fortsetzen aus|Annuler la reprise
Auto-resume|Auto-hervatten|Auto-Fortsetzung|Reprise auto
Flight details|Vluchtgegevens|Flugdetails|Détails du vol
Edit the active speed limits|Pas de snelheidsgrenzen aan|Geschwindigkeitsgrenzen ändern|Modifier les limites de vitesse
More settings|Meer instellingen|Mehr Einstellungen|Plus de réglages
Hide settings|Instellingen verbergen|Einstellungen ausblenden|Masquer les réglages
Flight control|Besturing|Flugsteuerung|Commandes de vol
Automatic V/S|Auto V/S|Automatische V/S|V/S automatique
Max V/S|Max. V/S|Max. V/S|V/S maxi
Smoothing|Demping|Glättung|Lissage
Manual|Handmatig|Manuell|Manuel
Manual smoothing samples|Aantal metingen voor demping|Messwerte für Glättung|Nombre de mesures de lissage
Auto AP / A/T / V/S|Auto AP / A/T / V/S|AP / A/T / V/S auto|AP / A/T / V/S auto
Airspeed|Vliegsnelheid|Fluggeschwindigkeit|Vitesse air
Minimum IAS|Min. IAS|Minimale IAS|IAS minimale
Manual maximum|Eigen maximum|Manuelles Maximum|Maximum manuel
Mach cap|Mach-limiet|Mach-Grenze|Mach maximal
Altitude ceiling|Max. hoogte|Maximale Höhe|Altitude limite
Circle below threshold|Cirkel onder grens|Unter Grenze kreisen|Virer sous le seuil
Lead height (AGL)|Hoogte leider (AGL)|Leader-Höhe (AGL)|Hauteur leader (AGL)
Circle IAS|IAS in cirkel|IAS im Kreis|IAS en cercle
Last course · 45 s|Laatste koers · 45 s|Letzter Kurs · 45 s|Dernier cap · 45 s
Continue on estimated lead data for up to 45 seconds. Available with Auto-resume and Route off.|Vlieg tot 45 seconden door met geschatte gegevens. Zet auto-hervatten en route uit.|Bis zu 45 Sekunden mit geschätzten Daten weiterfliegen. Auto-Fortsetzung und Route müssen aus sein.|Continuez jusqu’à 45 secondes avec des données estimées. Désactivez la reprise auto et le suivi de route.
Automatic updates|Automatisch bijwerken|Automatische Updates|Mises à jour auto
Read only|Alleen lezen|Nur lesen|Lecture seule
How to fly yourself|Zelf vliegen|Selbst fliegen|Piloter vous-même
About Read only|Uitleg over Alleen lezen|Hilfe zu Nur lesen|Aide sur la lecture seule
Dev mode · auto-send|Dev-modus · auto-verzenden|Dev-Modus · Auto-Versand|Mode dev · envoi auto
Automatically send flight diagnostics to the developer|Stuur automatisch vluchtgegevens naar de ontwikkelaar|Flugdaten automatisch an den Entwickler senden|Envoyer automatiquement les données de vol au développeur
What is recorded?|Wat wordt vastgelegd?|Was wird erfasst?|Quelles données sont enregistrées ?
About Dev mode|Uitleg over Dev-modus|Hilfe zum Dev-Modus|Aide sur le mode dev
Check for updates|Updates zoeken|Updates suchen|Vérifier les mises à jour
Scan MSFS|MSFS scannen|MSFS durchsuchen|Analyser MSFS
Traffic diagnostics|Verkeersgegevens|Verkehrsdaten|Données de trafic
Relay|Server|Server|Serveur
Simulation rate and real-time catch-up estimates|Simsnelheid en geschatte inhaaltijd|Simulationsrate und geschätzte Aufholzeit|Vitesse de simulation et temps de rattrapage estimé
Context help|Hulp bij deze weergave|Hilfe zu dieser Ansicht|Aide sur cet écran
Help|Hulp|Hilfe|Aide
Update now|Nu bijwerken|Jetzt aktualisieren|Mettre à jour
Skip for now|Nu overslaan|Später|Plus tard
Close dialog|Venster sluiten|Fenster schließen|Fermer la fenêtre
You fly|Jij vliegt|Du fliegst|Vous pilotez
Stall warning. Flight suggestions paused.|Overtrekwaarschuwing. Vliegadvies gepauzeerd.|Überziehwarnung. Flughinweise pausiert.|Alerte de décrochage. Conseils de vol suspendus.
Pilot action|Zelf doen|Deine Aufgabe|À vous
Check MCP|Controleer MCP|MCP prüfen|Vérifiez le MCP
Waiting for V/S|Wachten op V/S|Warte auf V/S|En attente de V/S
Press SPD INTV to show the speed.|Druk op SPD INTV voor de snelheid.|SPD INTV für die Geschwindigkeit drücken.|Appuyez sur SPD INTV pour afficher la vitesse.
Match HDG to your current heading first.|Zet HDG eerst op je huidige koers.|HDG zuerst auf den aktuellen Kurs stellen.|Réglez d’abord HDG sur le cap actuel.
Press HDG SEL to leave LNAV.|Druk op HDG SEL om LNAV te verlaten.|HDG SEL drücken, um LNAV zu verlassen.|Appuyez sur HDG SEL pour quitter LNAV.
Select HDG SEL on the MCP.|Kies HDG SEL op het MCP.|HDG SEL am MCP wählen.|Sélectionnez HDG SEL sur le MCP.
Select V/S on the MCP.|Kies V/S op het MCP.|V/S am MCP wählen.|Sélectionnez V/S sur le MCP.
Select V/S to leave VNAV.|Kies V/S om VNAV te verlaten.|V/S wählen, um VNAV zu verlassen.|Sélectionnez V/S pour quitter VNAV.
Engage CMD A or CMD B.|Schakel CMD A of CMD B in.|CMD A oder CMD B einschalten.|Activez CMD A ou CMD B.
Set A/T to ARM.|Zet A/T op ARM.|A/T auf ARM stellen.|Placez A/T sur ARM.
Follow stopped|Volgen gestopt|Folgeflug beendet|Suivi arrêté
Pick a pilot, then click Preview flight.|Kies een piloot en klik op Vlucht bekijken.|Wähle einen Piloten und klicke auf Flugvorschau.|Choisissez un pilote et cliquez sur Aperçu du vol.
Click Preview flight to see what to set.|Klik op Vlucht bekijken voor de advieswaarden.|Klicke für die Vorschläge auf Flugvorschau.|Cliquez sur Aperçu du vol pour voir les réglages conseillés.
You fly. Follow the suggested values below.|Je vliegt zelf. Bekijk de waarden hieronder.|Du fliegst selbst. Beachte die Werte unten.|Vous pilotez. Consultez les valeurs ci-dessous.
Magnetic heading|Magnetische koers|Magnetischer Kurs|Cap magnétique
Vertical speed|Verticale snelheid|Vertikalgeschwindigkeit|Vitesse verticale
Look below the button for speed, heading, altitude and climb or descent rate. For example, 250 knots and 270° means fly west at 250 knots.|Onder de knop zie je snelheid, koers, hoogte en stijg- of daalsnelheid. Bij 250 knopen en 270° vlieg je met 250 knopen naar het westen.|Unter der Taste siehst du Geschwindigkeit, Kurs, Höhe und Steig- oder Sinkrate. 250 Knoten und 270° bedeuten, dass du mit 250 Knoten nach Westen fliegst.|Sous le bouton, vous verrez la vitesse, le cap, l’altitude et la vitesse verticale. Avec 250 nœuds et un cap de 270°, volez vers l’ouest à 250 nœuds.
next to Relay for more details. A grey dash means the reading is missing.|naast Server voor meer informatie. Een grijs streepje betekent dat de meting ontbreekt.|neben Server für Details. Ein grauer Strich bedeutet, dass der Messwert fehlt.|à côté de Serveur pour plus de détails. Un tiret gris indique une mesure absente.
A flashing message shows a step to take in the cockpit. If following stopped, check the cockpit before you start again.|Een knipperende melding vertelt je wat je in de cockpit moet doen. Is het volgen gestopt? Controleer de cockpit voordat je opnieuw begint.|Ein blinkender Hinweis zeigt, was du im Cockpit tun musst. Prüfe das Cockpit, bevor du den Folgeflug erneut startest.|Un message clignotant indique quoi faire dans le cockpit. Si le suivi s’est arrêté, vérifiez le cockpit avant de le relancer.
Press the heading knob to select HDG SEL.|Druk op de koersknop om HDG SEL te kiezen.|Drücke den Kursknopf für HDG SEL.|Appuyez sur le sélecteur de cap pour activer HDG SEL.
Switch TRK to HDG and check HDG SEL.|Schakel van TRK naar HDG en controleer HDG SEL.|Wechsle von TRK auf HDG und prüfe HDG SEL.|Passez de TRK à HDG et vérifiez HDG SEL.
Select HDG / V/S on the FCU.|Kies HDG / V/S op de FCU.|Wähle am FCU HDG / V/S.|Sélectionnez HDG / V/S sur le FCU.
Select speed on the FCU.|Kies de snelheid op de FCU.|Wähle die Geschwindigkeit am FCU.|Sélectionnez la vitesse sur le FCU.
Select heading on the FCU.|Kies de koers op de FCU.|Wähle den Kurs am FCU.|Sélectionnez le cap sur le FCU.
Set the FCU altitude step to 100 ft.|Zet de hoogtestap op de FCU op 100 ft.|Stelle am FCU Höhenschritte von 100 ft ein.|Réglez le pas d’altitude du FCU sur 100 ft.
Select a speed mode to open the PMDG speed window.|Kies een snelheidsmodus zodat je de snelheid op het PMDG-paneel ziet.|Wähle einen Geschwindigkeitsmodus für das PMDG-Geschwindigkeitsfenster.|Choisissez un mode vitesse pour ouvrir la fenêtre de vitesse PMDG.
Engage CMD A or CMD B for altitude control.|Zet CMD A of CMD B aan om de hoogte te volgen.|Schalte für die Höhensteuerung CMD A oder CMD B ein.|Activez CMD A ou CMD B pour suivre l’altitude.
Turn on the autopilot for altitude control.|Zet de automatische piloot aan om de hoogte te volgen.|Schalte für die Höhensteuerung den Autopiloten ein.|Activez le pilote automatique pour suivre l’altitude.
Select V/S or ALT HOLD in the cockpit.|Kies V/S of ALT HOLD in de cockpit.|Wähle im Cockpit V/S oder ALT HOLD.|Sélectionnez V/S ou ALT HOLD dans le cockpit.
Check the autopilot and the A/T arm switch.|Controleer de automatische piloot en de A/T ARM-schakelaar.|Prüfe den Autopiloten und den Schalter A/T ARM.|Vérifiez le pilote automatique et le commutateur A/T ARM.
Check that the autopilot is on.|Controleer of de automatische piloot aanstaat.|Prüfe, ob der Autopilot eingeschaltet ist.|Vérifiez que le pilote automatique est actif.
Check the A/T arm switch.|Controleer de A/T ARM-schakelaar.|Prüfe den Schalter A/T ARM.|Vérifiez le commutateur A/T ARM.
Check V/S mode in the cockpit.|Controleer de V/S-modus in de cockpit.|Prüfe den V/S-Modus im Cockpit.|Vérifiez le mode V/S dans le cockpit.
Check the autopilot modes.|Controleer de standen van de automatische piloot.|Prüfe die Autopilotmodi.|Vérifiez les modes du pilote automatique.
Check the heading selector.|Controleer de koersknop.|Prüfe den Kurswähler.|Vérifiez le sélecteur de cap.
Check the speed selector.|Controleer de snelheidsknop.|Prüfe den Geschwindigkeitsregler.|Vérifiez le sélecteur de vitesse.
Check the altitude selector.|Controleer de hoogteknop.|Prüfe den Höhenregler.|Vérifiez le sélecteur d’altitude.
You fly.|Je vliegt zelf.|Du fliegst selbst.|Vous pilotez.
WingMan shows you which settings to use. It does not move the controls.|WingMan stelt waarden voor. Jij bedient het vliegtuig.|WingMan schlägt Werte vor. Du bedienst das Flugzeug.|WingMan propose des réglages. Vous gardez les commandes.
You fly. WingMan shows you which settings to use. It does not move the controls.|Je vliegt zelf. WingMan stelt waarden voor en bedient het vliegtuig niet.|Du fliegst selbst. WingMan schlägt Werte vor und greift nicht ein.|Vous pilotez. WingMan propose des réglages sans toucher aux commandes.
Use this to practise flying next to a friend.|Oefen zo hoe je naast een vriend vliegt.|Übe so, neben einem Freund zu fliegen.|Entraînez-vous à voler à côté d’un ami.
Pick a pilot. Click|Kies een piloot. Klik op|Wähle einen Piloten. Klicke auf|Choisissez un pilote. Cliquez sur
, then|, daarna op|, dann auf|, puis sur
next to Relay at the bottom of the main window. WingMan might suggest 250 knots and a heading of 270° (west). You decide what to set.|naast Server onderaan het hoofdvenster. WingMan stelt bijvoorbeeld 250 knopen en koers 270° (west) voor. Jij kiest wat je instelt.|neben Server unten im Hauptfenster. WingMan schlägt zum Beispiel 250 Knoten und Kurs 270° (Westen) vor. Du entscheidest, was du einstellst.|à côté de Serveur, en bas de la fenêtre principale. WingMan peut suggérer 250 nœuds et un cap de 270° (ouest). Vous choisissez vos réglages.
To let WingMan fly, stop the preview, turn off Read only and click|Wil je WingMan laten vliegen? Sluit het voorbeeld, zet Alleen lezen uit en klik op|Soll WingMan fliegen? Beende die Vorschau, schalte Nur lesen aus und klicke auf|Pour laisser WingMan piloter, fermez l’aperçu, désactivez Lecture seule et cliquez sur
Read only resets when you close WingMan. You can use Dev mode without it.|Alleen lezen gaat uit als je WingMan sluit. Je kunt Dev-modus ook zonder deze optie gebruiken.|Beim Schließen schaltet sich Nur lesen aus. Der Dev-Modus funktioniert auch ohne diese Option.|La lecture seule se désactive à la fermeture de WingMan. Le mode dev fonctionne aussi sans elle.
Flight help|Hulp bij vliegen|Flughilfe|Aide au vol
Who is flying?|Wie vliegt er?|Wer fliegt?|Qui pilote ?
Check the status beside the button. In Read only, you fly.|Kijk naast de knop. Bij Alleen lezen vlieg je zelf.|Sieh neben der Taste nach. Bei Nur lesen fliegst du selbst.|Regardez à côté du bouton. En lecture seule, vous pilotez.
How to use Read only|Zo werkt Alleen lezen|So funktioniert Nur lesen|Comment utiliser la lecture seule
Blue is the pilot you follow. Yellow is you. The square is where you want to be (your slot). The open circle shows where you may be in 10 seconds.|Blauw is de piloot die je volgt. Geel ben jij. Het vierkant is je doel. Het open rondje toont waar je over 10 seconden kunt zijn.|Blau ist der Pilot, dem du folgst. Gelb bist du. Das Quadrat ist dein Ziel. Der offene Kreis zeigt, wo du in 10 Sekunden sein könntest.|Le pilote suivi est en bleu. Vous êtes en jaune. Le carré est votre cible. Le cercle vide indique où vous pourriez être dans 10 secondes.
Click|Klik op|Klicke auf|Cliquez sur
to see how long it may take. A missing time does not mean following stopped.|voor de geschatte tijd. Zonder tijd kan WingMan nog steeds volgen.|für die geschätzte Zeit. Auch ohne Zeitangabe kann WingMan weiter folgen.|pour voir le temps estimé. Le suivi peut continuer même sans estimation.
Not lined up yet|Nog niet op koers|Noch nicht auf Kurs|Trajectoire à ajuster
Route not started|Route nog niet gestart|Route noch nicht gestartet|Route non commencée
Start a preview or follow the lead to record the route.|Start de voorvertoning of volg de leider om de route op te nemen.|Starte die Vorschau oder folge dem Leader, um die Route aufzuzeichnen.|Lancez l’aperçu ou suivez le leader pour enregistrer son trajet.
Click the gap below the ETA for details. A dash means the estimate is unavailable. Check the status beside the follow button to see who is flying.|Klik onder de aankomsttijd op de afstandsverandering voor uitleg. Een streepje betekent dat de schatting ontbreekt. Naast de volgknop zie je wie er stuurt.|Klicke unter der Ankunftszeit auf die Abstandsänderung für Details. Ein Strich bedeutet, dass die Schätzung fehlt. Neben der Folgetaste siehst du, wer steuert.|Cliquez sur la variation de distance sous l’heure d’arrivée pour en savoir plus. Un tiret indique une estimation indisponible. Le statut à côté du bouton de suivi indique qui pilote.
Gap not closing|Afstand neemt niet af|Abstand bleibt groß|Écart persistant
(No closure) means the gap is shrinking by less than 2 ft per second or is getting wider.|betekent dat je minder dan 2 ft per seconde inloopt of dat de afstand groeit.|bedeutet, dass du weniger als 2 ft pro Sekunde aufholst oder der Abstand wächst.|signifie que l’écart diminue de moins de 2 ft par seconde ou augmente.
Open|Open|Öffne|Ouvrez
and choose|en kies|und wähle|et choisissez
to fly the same turns. Click a slider and use the arrow keys for small changes. Press 0 to centre a slider.|om dezelfde bochten te vliegen. Klik op een schuif en gebruik de pijltjestoetsen voor kleine stappen. Met 0 zet je hem in het midden.|für dieselben Kurven. Klicke auf einen Regler. Mit den Pfeiltasten änderst du ihn in kleinen Schritten. Mit 0 stellst du ihn mittig.|pour suivre les mêmes virages. Cliquez sur un curseur. Utilisez les flèches pour les petits réglages et la touche 0 pour le centrer.
With WingMan active, press|Druk in het WingMan-venster op|Drücke im WingMan-Fenster|Dans la fenêtre WingMan, appuyez sur
to stop following. Check the autopilot, throttle and climb rate. Their settings stay in place.|om het volgen te stoppen. Controleer de automatische piloot, het gas en de klimsnelheid. De instellingen blijven staan.|zum Beenden des Folgeflugs. Prüfe Autopilot, Schub und Steigrate. Die Einstellungen bleiben erhalten.|pour arrêter le suivi. Vérifiez le pilote automatique, la poussée et le taux de montée. Les réglages restent en place.
Dev mode|Dev-modus|Dev-Modus|Mode dev
Aircraft|Toestel|Flugzeug|Avion
Panel data|Paneelgegevens|Cockpitdaten|Données du tableau de bord
Local samples / events|Lokale metingen / acties|Messwerte / Ereignisse|Mesures / événements
Sharing|Verzending|Versand|Envoi
Dev mode off|Dev-modus uit|Dev-Modus aus|Mode dev désactivé
Receiving|Ontvangst actief|Empfang aktiv|Réception en cours
Waiting for panel|Wachten op paneel|Warte auf Cockpit|En attente du tableau de bord
Clearing queue|Wachtrij wissen|Leere Warteschlange|Suppression en cours
rolling|meeschuivend|fortlaufend|en continu
Off|Uit|Aus|Désactivé
On|Aan|Ein|Activé
Preview only. No data leaves this page.|Voorbeeld. Deze pagina verzendt niets.|Vorschau. Diese Seite sendet keine Daten.|Aperçu. Cette page n’envoie rien.
Dev mode sends flight data to the developer. It stays on after updates and on your next flight. You can fly alone.|Dev-modus stuurt vluchtgegevens naar de ontwikkelaar. Hij blijft aan na updates en bij je volgende vlucht. Je kunt ook alleen vliegen.|Der Dev-Modus sendet Flugdaten an den Entwickler. Er bleibt nach Updates und beim nächsten Flug aktiv. Du kannst allein fliegen.|Le mode dev envoie les données de vol au développeur. Il reste actif après les mises à jour et au prochain vol. Vous pouvez voler seul.
Live traffic comes first. If the connection slows down, uploads wait. They speed up when you park.|Liveverkeer gaat voor. Bij vertraging wacht de verzending. Op de grond gaat die sneller zodra je stilstaat.|Live-Daten haben Vorrang. Bei langsamer Verbindung wartet der Versand. Im Stand am Boden wird er schneller.|Le trafic en direct passe en premier. Si la connexion ralentit, l’envoi attend. Il s’accélère à l’arrêt au sol.
Offline? WingMan keeps up to 128 MiB and retries later. When full, recording pauses. Turning Dev mode off deletes unsent data.|Offline? WingMan bewaart tot 128 MiB en probeert het later opnieuw. Bij een volle wachtrij pauzeert de opname. Dev-modus uitzetten wist onverzonden gegevens.|Offline? WingMan speichert bis zu 128 MiB und versucht es später erneut. Bei vollem Speicher pausiert die Aufnahme. Beim Abschalten werden ungesendete Daten gelöscht.|Hors ligne ? WingMan garde jusqu’à 128 Mio et réessaie plus tard. L’enregistrement s’arrête si la file est pleine. Désactiver le mode dev efface les données non envoyées.
Reports leave out names, pilot IDs, GPS positions and IP addresses. The web server logs your connection IP separately. Reports expire after 14 days.|Rapporten bevatten geen namen, piloot-ID’s, gps-posities of IP-adressen. De webserver registreert je IP-adres apart. Rapporten vervallen na 14 dagen.|Berichte enthalten keine Namen, Piloten-IDs, GPS-Positionen oder IP-Adressen. Der Webserver protokolliert die IP separat. Berichte verfallen nach 14 Tagen.|Les rapports excluent les noms, identifiants de pilote, positions GPS et adresses IP. Le serveur web journalise l’adresse IP séparément. Les rapports expirent après 14 jours.
WingMan records your aircraft type, version, settings, flight data, nearby aircraft movement, commands, responses, delays and errors. On the ground it includes GSX status, jetway movement, relative door position and object counts. No log files are sent.|WingMan registreert toesteltype, versie, instellingen, vluchtgegevens, verkeer, opdrachten, reacties, vertraging en fouten. Op de grond ook GSX-status, slurfbewegingen, deurpositie op je toestel en aantallen objecten. Er worden geen logbestanden verstuurd.|WingMan erfasst Flugzeugtyp, Version, Einstellungen, Flugdaten, Verkehr, Befehle, Reaktionen, Verzögerungen und Fehler. Am Boden auch GSX-Status, Bewegungen der Fluggastbrücke, Türposition am Flugzeug und Anzahl der Objekte. Keine Protokolldateien werden gesendet.|WingMan enregistre le type d’avion, la version, les réglages, les données de vol, le trafic, les commandes, les réactions, les délais et les erreurs. Au sol aussi, l’état de GSX, les mouvements des passerelles, la position de la porte sur l’avion et le nombre d’objets. Aucun fichier journal n’est envoyé.
Optional copies cover up to 2 hours of recent samples and stay on your PC.|Een eigen kopie bevat tot 2 uur aan recente metingen en blijft op je pc.|Eine eigene Kopie enthält bis zu 2 Stunden aktueller Messwerte und bleibt auf deinem PC.|Une copie facultative couvre jusqu’à 2 heures de mesures récentes et reste sur votre PC.
Save recent samples locally|Recente metingen opslaan op deze pc|Letzte Messwerte lokal speichern|Enregistrer les mesures récentes sur ce PC
Checking…|Zoeken…|Suche läuft…|Vérification…
Checking updates…|Updates zoeken…|Suche Updates…|Recherche de mises à jour…
Update in|Update over|Update in|Mise à jour dans
Update available|Update beschikbaar|Update verfügbar|Mise à jour disponible
Updating…|Bijwerken…|Aktualisiere…|Mise à jour…
Check failed|Controle mislukt|Prüfung fehlgeschlagen|Échec de la vérification
Update failed|Bijwerken mislukt|Update fehlgeschlagen|Échec de la mise à jour
Downloading…|Downloaden…|Lade herunter…|Téléchargement…
No updates found.|Geen updates gevonden.|Keine Updates gefunden.|Aucune mise à jour trouvée.
Update skipped for now.|Update nu overgeslagen.|Update vorerst übersprungen.|Mise à jour reportée.
Scanning…|Zoeken…|Suche…|Recherche…
Follow off|Volgen uit|Folgen aus|Suivi désactivé
Ready to follow|Klaar om te volgen|Bereit zum Folgen|Prêt à suivre
Follow unavailable|Volgen niet mogelijk|Folgen nicht möglich|Suivi indisponible
Ready to circle|Klaar om te cirkelen|Bereit zum Kreisen|Prêt à tourner
Waiting for data|Wachten op gegevens|Warte auf Daten|En attente de données
Waiting for MSFS|Wachten op MSFS|Warte auf MSFS|En attente de MSFS
Reconnecting to MSFS…|MSFS opnieuw verbinden…|MSFS erneut verbinden…|Reconnexion à MSFS…
MSFS connection lost|MSFS-verbinding weg|MSFS-Verbindung getrennt|Connexion à MSFS perdue
Connection lost. Retrying automatically.|Verbinding verbroken. WingMan probeert het opnieuw.|Verbindung getrennt. WingMan verbindet sich erneut.|Connexion perdue. WingMan réessaie automatiquement.
Select a live aircraft|Kies een live toestel|Flugzeug mit aktuellen Daten wählen|Sélectionnez un avion actif
Checking flight modes|Vliegmodi controleren|Prüfe Flugmodi|Vérification des modes de vol
Set simulation rate to 1×|Zet de sim op 1×|Simulation auf 1× stellen|Réglez la simulation sur 1×
Take off and climb to 500 ft AGL|Stijg op tot 500 ft AGL|Starte und steige auf 500 ft über Grund|Décollez et montez à 500 ft au-dessus du sol
Climb to 500 ft AGL|Klim naar 500 ft AGL|Steige auf 500 ft über Grund|Montez à 500 ft au-dessus du sol
Simulation paused|Simulatie gepauzeerd|Simulation pausiert|Simulation en pause
Waiting for fresh lead data|Wacht op nieuwe posities|Warte auf neue Daten des Leaders|En attente de données du leader
No usable position|Geen bruikbare positie|Keine gültige Position|Position inutilisable
Choose a control axis|Kies snelheid, koers of hoogte|Wähle Tempo, Kurs oder Höhe|Choisissez la vitesse, le cap ou l’altitude
Check the highlighted settings|Controleer gemarkeerde velden|Prüfe die markierten Einstellungen|Vérifiez les réglages indiqués
Lead AGL unavailable|AGL van leider onbekend|Höhe über Grund unbekannt|Hauteur du leader inconnue
Choose a non-zero separation|Kies een afstand boven 0|Wähle einen Abstand größer null|Choisissez un écart supérieur à zéro
Preview · No commands sent|Voorbeeld · Geen opdrachten|Vorschau · Keine Befehle|Aperçu · Aucune commande
No commands sent|Geen opdrachten|Keine Befehle gesendet|Aucune commande envoyée
Stop the preview. You keep flying.|Sluit het voorbeeld. Je vliegt zelf verder.|Vorschau beenden. Du fliegst weiter.|Fermez l’aperçu. Vous continuez à piloter.
Stop following. Keep the current cockpit settings.|Stop het volgen. De cockpitinstellingen blijven staan.|Folgeflug beenden. Die Cockpiteinstellungen bleiben erhalten.|Arrêtez le suivi. Les réglages du cockpit restent en place.
You fly. Click AP to see the suggested settings.|Je vliegt zelf. Klik op AP voor de voorgestelde waarden.|Du fliegst selbst. Klicke für Vorschläge auf AP.|Vous pilotez. Cliquez sur AP pour voir les suggestions.
You fly. Click AP to see suggested settings.|Je vliegt zelf. Klik op AP voor de voorgestelde waarden.|Du fliegst selbst. Klicke für Vorschläge auf AP.|Vous pilotez. Cliquez sur AP pour voir les suggestions.
Data hold · Commands paused|Sturing wacht op data|Warte auf Daten · Befehle pausiert|Données en attente · Commandes suspendues
Last known course|Laatst bekende koers|Letzter bekannter Kurs|Dernier cap connu
Preparing to follow|Volgen voorbereiden|Folgeflug vorbereiten|Préparation du suivi
Recording route|Route opnemen|Route aufzeichnen|Enregistrement de la route
Waiting for track|Wachten op koers|Warte auf Flugrichtung|En attente de trajectoire
Climb paused|Klim gepauzeerd|Steigflug pausiert|Montée en pause
Altitude limit|Hoogtelimiet|Höhenlimit|Limite d’altitude
Passing through|Doel passeren|Durchflug|Passage sur la cible
Ahead hold|Voorbij de leider|Vorausflug|Devant le leader
Lead turning|Leider draait|Leader dreht|Virage du leader
Leaving slot|Van doel af|Vom Ziel weg|Éloignement
Height not closing|Hoogteverschil blijft|Höhendifferenz bleibt|Écart d’altitude stable
No motion data|Beweging onbekend|Keine Bewegungsdaten|Mouvement inconnu
On ground|Op de grond|Am Boden|Au sol
Ground services|Gronddiensten|Bodendienste|Services au sol
Last known|Laatst bekend|Letzter Stand|Dernier état
Estimated|Geschat|Geschätzt|Estimé
Parked · held|Stil · bewaard|Parkt · Standbild|Garé · en attente
Last known position. Waiting for new data.|Laatst bekende positie. Wachten op nieuwe gegevens.|Letzte bekannte Position. Warte auf neue Daten.|Dernière position connue. En attente de données.
Ground speed|Grondsnelheid|Bodentempo|Vitesse sol
Taxiing|Taxiën|Rollt|Roulage
At gate|Aan de gate|Am Gate|À la porte
Parked|Geparkeerd|Geparkt|Stationné
Stopped|Staat stil|Steht|À l’arrêt
Pushback|Pushback|Pushback|Repoussage
Loading bags|Bagage laden|Gepäck laden|Chargement bagages
Unloading bags|Bagage lossen|Gepäck ausladen|Déchargement bagages
Boarding|Instappen|Einsteigen|Embarquement
Disembarking|Uitstappen|Aussteigen|Débarquement
Refueling|Tanken|Betanken|Avitaillement
Catering|Catering|Catering|Restauration
De-icing|Ontijzelen|Enteisung|Dégivrage
Cleaning|Schoonmaak|Reinigung|Nettoyage
Water service|Watertank vullen|Frischwasser|Eau potable
Lavatory service|Toiletservice|WC-Service|Vidange
Passengers|Passagiers|Passagiere|Passagers
Ground crew|Grondpersoneel|Bodenpersonal|Personnel au sol
Baggage and equipment|Bagage en materieel|Gepäck und Geräte|Bagages et matériel
Jetway moving|Slurf beweegt|Brücke bewegt sich|Passerelle mobile
Moving stairs|Trap verplaatsen|Treppe bewegt sich|Escalier en mouvement
GPU service|Grondstroom|Bodenstrom|Alimentation au sol
Power units|Stroomwagens|Stromaggregate|Groupes électriques
Baggage carts|Bagagekarren|Gepäckwagen|Chariots à bagages
Stairs|Trappen|Treppen|Escaliers
Loaders|Laders|Ladefahrzeuge|Chargeurs
Buses|Bussen|Busse|Bus
Fuel trucks|Tankwagens|Tankwagen|Camions-citernes
Catering trucks|Cateringwagens|Cateringfahrzeuge|Camions de restauration
Tugs|Trekkers|Schlepper|Tracteurs
Service vehicles|Dienstwagens|Servicefahrzeuge|Véhicules de service
External power available|Grondstroom beschikbaar|Bodenstrom verfügbar|Alimentation au sol disponible
Jetway attached|Slurf aangesloten|Brücke angedockt|Passerelle connectée
Jetway attached at pilot|Slurf bij piloot aangesloten|Brücke beim Piloten angedockt|Passerelle reliée chez le pilote
No local match|Geen lokale match|Keine Zuordnung|Sans correspondance
Free in MSFS|Hier vrij|Hier frei|Libre ici
Your jetway|Jouw slurf|Deine Fluggastbrücke|Votre passerelle
Docked in MSFS|Hier aangesloten|Hier angedockt|Reliée ici
Busy in MSFS|Hier bezet|Hier belegt|Occupée ici
Attached|Aangesloten|Angedockt|Connectée
Connecting|Aankoppelen|Andocken|Connexion
Disconnecting|Afkoppelen|Abdocken|Déconnexion
Door index|Deurindex|Türindex|Indice de porte
Open doors|Open deuren|Offene Türen|Portes ouvertes
Aircraft status|Toestelstatus|Flugzeugstatus|État de l’avion
Gear · nose / left / right|Gestel · neus / links / rechts|Fahrwerk · Bug / links / rechts|Train · nez / gauche / droite
Flaps · L / R|Flaps · L / R|Landeklappen · L / R|Volets · G / D
Slats · L / R|Slats · L / R|Vorflügel · L / R|Becs · G / D
Spoilers · L / R|Spoilers · L / R|Spoiler · L / R|Spoilers · G / D
Ailerons · L / R|Rolroeren · L / R|Querruder · L / R|Ailerons · G / D
Elevator|Hoogteroer|Höhenruder|Gouverne de profondeur
Rudder|Richtingsroer|Seitenruder|Gouverne de direction
Set speed, ALT and V/S manually.|Regel snelheid, ALT en V/S zelf.|Tempo, ALT und V/S selbst regeln.|Réglez la vitesse, ALT et V/S vous-même.
Set ALT and V/S manually. Toggle Altitude off and on to retry.|Regel ALT en V/S zelf. Zet Hoogte uit en aan voor een nieuwe poging.|ALT und V/S selbst regeln. Höhe aus- und wieder einschalten.|Réglez ALT et V/S. Désactivez puis réactivez Altitude pour réessayer.
Set speed manually. Toggle Speed off and on to retry.|Regel zelf de snelheid. Zet Snelheid uit en aan om opnieuw te proberen.|Tempo selbst regeln. Zum Wiederholen Tempo aus- und einschalten.|Gérez la vitesse. Désactivez puis réactivez Vitesse pour réessayer.
Flap gauges · L / R|Flapmeters · L / R|Klappenanzeige · L / R|Indicateurs de volets · G / D
Fenix light switches. AUTO depends on flight phase.|Fenix-lichtschakelaars. AUTO hangt af van de vluchtfase.|Fenix-Lichtschalter. AUTO hängt von der Flugphase ab.|Interrupteurs Fenix. AUTO dépend de la phase de vol.
PMDG flap indicators and turnoff switches. Other values from MSFS.|Flapmeters en TURN OFF van PMDG. Overige waarden van MSFS.|Klappenanzeigen und TURN OFF von PMDG. Übrige Werte aus MSFS.|Indicateurs de volets et TURN OFF de PMDG. Autres valeurs de MSFS.
Reported by MSFS. Some add-ons use custom systems.|MSFS-waarden. Sommige add-ons gebruiken eigen systemen.|MSFS-Werte. Einige Add-ons nutzen eigene Systeme.|Données MSFS. Certains modules utilisent leurs propres systèmes.
Ground data unavailable.|Geen actuele grondgegevens.|Keine aktuellen Bodendaten.|Données au sol indisponibles.
Show vehicles in MSFS|Voertuigen tonen in MSFS|Fahrzeuge in MSFS zeigen|Afficher les véhicules dans MSFS
Not detected|Niet gevonden|Nicht erkannt|Non détecté
This pilot has not updated yet and is using an older version of WingMan.|Deze piloot heeft WingMan nog niet bijgewerkt en gebruikt een oudere versie.|Dieser Pilot hat WingMan noch nicht aktualisiert und nutzt eine ältere Version.|Ce pilote n’a pas encore mis à jour WingMan et utilise une version plus ancienne.
Couatl stopped|Couatl staat uit|Couatl gestoppt|Couatl arrêté
Waiting for GSX|Wachten op GSX|Warte auf GSX|En attente de GSX
No reply|Geen antwoord|Keine Antwort|Aucune réponse
No valid data|Geen geldige data|Ungültige Daten|Données invalides
Update GSX Pro|Werk GSX Pro bij|GSX Pro aktualisieren|Mettre GSX Pro à jour
Data received|Data ontvangen|Daten empfangen|Données reçues
GSX vehicles|GSX-voertuigen|GSX-Fahrzeuge|Véhicules GSX
In use|In gebruik|In Betrieb|En service
Linked to MSFS|Gekoppeld aan MSFS|Mit MSFS verknüpft|Liés à MSFS
Link not found|Koppeling ontbreekt|Verknüpfung fehlt|Lien introuvable
Map only|Alleen op de kaart|Nur auf der Karte|Carte uniquement
MSFS could not show some models. Check GSX Pro in the FSDT Installer.|MSFS kon sommige modellen niet tonen. Controleer GSX Pro in de FSDT Installer.|MSFS konnte einige Modelle nicht anzeigen. Prüfe GSX Pro im FSDT Installer.|MSFS n’a pas pu afficher certains modèles. Vérifiez GSX Pro dans FSDT Installer.
For 3D vehicles, install GSX Pro with the FSDT Installer. The map works without it.|Installeer GSX Pro via de FSDT Installer voor 3D-voertuigen. De kaart werkt ook zonder GSX.|Installiere GSX Pro für 3D-Fahrzeuge über den FSDT Installer. Die Karte funktioniert auch ohne GSX.|Pour voir les véhicules en 3D, installez GSX Pro via FSDT Installer. La carte fonctionne sans GSX.
Check the GSX Pro link to MSFS in the FSDT Installer.|Controleer in de FSDT Installer of GSX Pro aan MSFS is gekoppeld.|Prüfe im FSDT Installer die Verknüpfung von GSX Pro mit MSFS.|Vérifiez le lien entre GSX Pro et MSFS dans FSDT Installer.
Check Remote control server in GSX settings.|Controleer ‘Remote control server’ in de GSX-instellingen.|Prüfe „Remote control server“ in den GSX-Einstellungen.|Vérifiez « Remote control server » dans les paramètres de GSX.
Start Couatl for MSFS or check the FSDT Installer.|Start Couatl voor MSFS of controleer de FSDT Installer.|Starte Couatl für MSFS oder prüfe den FSDT Installer.|Lancez Couatl pour MSFS ou vérifiez FSDT Installer.
Check for GSX Pro updates in the FSDT Installer.|Controleer de FSDT Installer op updates voor GSX Pro.|Suche im FSDT Installer nach Updates für GSX Pro.|Vérifiez les mises à jour de GSX Pro dans FSDT Installer.
Read only is on. Vehicles appear in WingMan only.|Alleen lezen staat aan. Je ziet voertuigen alleen in WingMan.|Nur Lesen ist aktiv. Fahrzeuge erscheinen nur in WingMan.|Lecture seule active. Les véhicules sont visibles uniquement dans WingMan.
Visible in MSFS nearby|In de buurt in MSFS|In MSFS in der Nähe|À proximité dans MSFS
Visible in MSFS|Zichtbaar in MSFS|In MSFS sichtbar|Visibles dans MSFS
Vehicles appear within 2.5 NM.|Voertuigen verschijnen binnen 2,5 NM.|Fahrzeuge erscheinen ab 2,5 NM.|Les véhicules apparaissent à moins de 2,5 NM.
North up. Aircraft and jetways are schematic. Missing models appear here only.|Noord boven. Toestel en slurven zijn schematisch. Ontbrekende modellen zie je alleen hier.|Norden oben. Flugzeug und Brücken sind schematisch. Fehlende Modelle erscheinen nur hier.|Nord en haut. Avion et passerelles schématiques. Les modèles absents ne sont visibles qu’ici.
Clockwise orbit|Cirkel rechtsom|Rechtskreis|Cercle à droite
Gap change —|Afstandsverschil —|Abstandsänderung —|Variation d’écart —
Waiting for steady measurements.|Wacht op stabiele metingen.|Warte auf stabile Messwerte.|En attente de mesures stables.
The simulation is paused. There is no live movement.|De simulatie staat stil. Er is geen beweging.|Die Simulation ist pausiert. Es gibt keine Bewegung.|La simulation est en pause. Il n’y a aucun mouvement.
The distance forecast starts in flight.|De afstandsvoorspelling begint in de lucht.|Die Abstandsprognose beginnt im Flug.|La prévision de distance commence en vol.
The circle shows the orbit radius.|De cirkel toont de straal van de wachtcirkel.|Der Kreis zeigt den Radius der Warteschleife.|Le cercle indique le rayon de l’orbite.
Waiting for fresh positions from both aircraft.|Wacht op actuele posities van beide toestellen.|Warte auf aktuelle Positionen beider Flugzeuge.|En attente des positions récentes des deux avions.
The two speed readings for the lead disagree. Your own speed can differ.|De twee snelheidsmetingen van de leider verschillen. Jij mag sneller of langzamer vliegen.|Die beiden Geschwindigkeitswerte des Leaders weichen ab. Du darfst schneller oder langsamer fliegen.|Les deux mesures de vitesse du leader diffèrent. Votre vitesse peut être différente.
Waiting for reliable speeds and directions.|Wacht op betrouwbare snelheden en koersen.|Warte auf verlässliche Geschwindigkeiten und Kurse.|En attente de vitesses et de caps fiables.
The gap changes by less than 2 ft per second.|De afstand verandert minder dan 2 ft per seconde.|Der Abstand ändert sich um weniger als 2 ft pro Sekunde.|L’écart varie de moins de 2 ft par seconde.
The lead is turning. The 10-second forecast returns on a steady course.|De leider draait. Zodra de koers stabiel is, zie je weer 10 seconden vooruit.|Der Leader dreht. Bei stabilem Kurs siehst du wieder 10 Sekunden voraus.|Le leader tourne. La prévision à 10 secondes revient lorsque le cap se stabilise.
The route has not started. The number shows how fast the gap changes now.|De route is nog niet gestart. Het getal geeft aan hoe snel de afstand nu verandert.|Die Route wurde noch nicht gestartet. Der Wert zeigt die aktuelle Abstandsänderung.|La route n’a pas encore commencé. Le chiffre indique la variation actuelle de l’écart.
WingMan is recording the route. The number shows how fast the gap changes now.|WingMan neemt de route op. Het getal geeft aan hoe snel de afstand nu verandert.|WingMan zeichnet die Route auf. Der Wert zeigt die aktuelle Abstandsänderung.|WingMan enregistre la route. Le chiffre indique la variation actuelle de l’écart.
You are ahead of your position. The number shows how fast the gap changes now.|Je vliegt voor je volgpositie. Het getal geeft aan hoe snel de afstand nu verandert.|Du bist vor deiner Sollposition. Der Wert zeigt die aktuelle Abstandsänderung.|Vous êtes en avance sur la position prévue. Le chiffre indique la variation actuelle de l’écart.
The 10-second forecast needs normal simulation speed (1×).|Voor de voorspelling van 10 seconden moet de sim op 1× draaien.|Die 10-Sekunden-Prognose erfordert normale Simulationsgeschwindigkeit (1×).|La prévision à 10 secondes nécessite la vitesse normale de simulation (1×).
The selected height is out of reach. Only the current range rate is shown.|De gekozen hoogte is onbereikbaar. Je ziet alleen hoe snel de afstand nu verandert.|Die gewählte Höhe ist unerreichbar. Du siehst nur die aktuelle Abstandsänderung.|L’altitude choisie est inaccessible. Seule la variation actuelle de l’écart est affichée.
The arrow shows how much the gap may change in 10 seconds.|De pijl laat zien hoeveel de afstand in 10 seconden kan veranderen.|Der Pfeil zeigt, wie sich der Abstand in 10 Sekunden ändern könnte.|La flèche indique la variation possible de l’écart en 10 secondes.
Closing means the gap is shrinking. Opening means it is growing. The forecast does not control your aircraft.|Bij inloop wordt de afstand kleiner. Bij uitloop wordt hij groter. De voorspelling bestuurt je toestel niet.|Bei Annäherung sinkt der Abstand. Bei Entfernung wächst er. Die Prognose steuert dein Flugzeug nicht.|En approche, l’écart diminue. En éloignement, il augmente. La prévision ne pilote pas votre avion.
Steady range|Afstand gelijk|Abstand stabil|Écart stable
At the selected position|Op de gekozen plek|Am gewählten Ziel|Position atteinte
Already in position|Al op de juiste plek|Bereits am Ziel|Déjà en position
Held|Vast|Fest|Fixe
At speed limit|Snelheidsgrens bereikt|Tempolimit erreicht|Vitesse limite
Lead is still pulling away|Leider loopt nog uit|Abstand wächst weiter|Le leader s’éloigne encore
Holding course until the lead is ahead|Koers vasthouden tot de leider voorligt|Kurs halten, bis der Leader vorn ist|Cap maintenu jusqu’au retour du leader devant vous
ETA paused until the track settles|Tijd volgt zodra de koers stabiel is|Zeit folgt bei stabilem Kurs|Estimation après stabilisation de la route
V/S 0 · Recovering airspeed|V/S 0 · Snelheid herstellen|V/S 0 · Fahrt aufnehmen|V/S 0 · Reprise de vitesse
How fast the gap between planes changes. ETA is the time to the square.|Zo snel verandert de afstand. ETA is de tijd tot het vierkant.|So schnell ändert sich der Abstand. ETA ist die Zeit bis zum Quadrat.|Variation de la distance entre les avions. ETA indique le temps jusqu’au carré.
How is the arrival time calculated?|Hoe wordt de aankomsttijd berekend?|Wie wird die Ankunftszeit berechnet?|Comment le temps restant est-il calculé ?
At your current speed and direction you would pass beside the square. ETA returns when you line up.|Met je huidige snelheid en koers zou je langs het vierkant vliegen. Zodra je op koers ligt, zie je de aankomsttijd weer.|Mit deiner aktuellen Geschwindigkeit und Richtung würdest du am Quadrat vorbeifliegen. Die Ankunftszeit erscheint wieder, wenn der Kurs stimmt.|À cette vitesse et sur ce cap, vous passeriez à côté du carré. L’heure d’arrivée reviendra quand vous serez aligné.
The gap is shrinking by less than 2 ft per second or is getting wider. Compare both ground speeds.|Je loopt minder dan 2 ft per seconde in of de afstand groeit. Vergelijk de grondsnelheden.|Du holst weniger als 2 ft pro Sekunde auf oder der Abstand wächst. Vergleiche die Geschwindigkeiten über Grund.|L’écart diminue de moins de 2 ft par seconde ou augmente. Comparez les vitesses sol.
You are moving away from the square. Check your speed and heading.|Je vliegt van het vierkant weg. Controleer snelheid en koers.|Du entfernst dich vom Quadrat. Prüfe Tempo und Kurs.|Vous vous éloignez du carré. Vérifiez votre vitesse et votre cap.
You are still too high or too low. Check the set altitude and climb or descent rate.|Je vliegt nog te hoog of te laag. Controleer de ingestelde hoogte en stijg- of daalsnelheid.|Du fliegst noch zu hoch oder zu tief. Prüfe die eingestellte Höhe und Steig- oder Sinkrate.|Vous volez encore trop haut ou trop bas. Vérifiez l’altitude choisie et la vitesse verticale.
The other pilot is turning. Wait for a new time.|De ander draait. Wacht op een nieuwe tijd.|Der andere Pilot dreht. Warte auf eine neue Zeit.|L’autre pilote tourne. Attendez la nouvelle estimation.
WingMan needs more of the route before it can keep that distance.|WingMan heeft meer routegegevens nodig voor deze afstand.|Für diesen Abstand braucht WingMan mehr Routendaten.|Il faut enregistrer plus de trajet pour maintenir cette distance.
Waiting for the other pilot’s direction and speed.|Wachten op richting en snelheid van de ander.|Warte auf Richtung und Tempo des anderen Piloten.|En attente de la direction et de la vitesse de l’autre pilote.
WingMan slows your climb to help you regain speed.|WingMan vermindert de klim om weer snelheid te winnen.|WingMan senkt die Steigrate, damit du wieder Fahrt aufnimmst.|WingMan réduit la montée pour reprendre de la vitesse.
That height is above your limit or the aircraft limit.|Deze hoogte ligt boven je eigen limiet of die van het toestel.|Die Höhe liegt über deinem Limit oder dem des Flugzeugs.|Cette altitude dépasse votre limite ou celle de l’avion.
You are passing the square at a different speed or angle.|Je passeert het vierkant met een andere snelheid of richting.|Du passierst das Quadrat mit anderem Tempo oder Kurs.|Vous passez sur le carré à une vitesse ou un angle différent.
The lead is behind you. Check the current guidance status before changing course.|De leider vliegt achter je. Controleer de volgstatus voordat je van koers verandert.|Der Leader ist hinter dir. Prüfe vor dem Kurswechsel den Flugstatus.|Le leader est derrière vous. Vérifiez le suivi avant de changer de cap.
Click for details.|Klik voor uitleg.|Für Details klicken.|Cliquez pour les détails.
More position samples smooth out jumps. Fewer give a faster response. Auto uses fewer up close and more at a distance.|Meer positiemetingen dempen sprongen. Met minder metingen reageert WingMan sneller. Auto gebruikt er dichtbij minder en ver weg meer.|Mehr Positionswerte glätten Sprünge. Mit weniger Werten reagiert WingMan schneller. Auto nutzt in der Nähe weniger und in der Ferne mehr.|Plus de mesures de position atténuent les sauts. Avec moins de mesures, WingMan réagit plus vite. Le mode auto en utilise moins de près et plus de loin.
How smoothing works|Zo werkt demping|So funktioniert die Glättung|Comprendre le lissage
How circling works|Zo werkt cirkelen|So funktioniert das Kreisen|Comprendre le vol en cercle
Review limits|Controleer limieten|Grenzen prüfen|Vérifier les limites
Fallback|Reserve|Ersatz|Secours
AP off|AP uit|AP aus|AP désactivé
AP on|AP aan|AP ein|AP actif
MSFS offline|MSFS offline|MSFS offline|MSFS hors ligne
offline|offline|offline|hors ligne
Simulation rate · Real time|Simsnelheid · Werkelijke tijd|Simulationsrate · Echtzeit|Vitesse de simulation · Temps réel
Current rate|Huidige snelheid|Aktuelle Rate|Vitesse actuelle
Use 1× to follow. Changing the speed of the sim can stop following. WingMan never changes it.|Gebruik 1× om te volgen. Een andere simsnelheid kan het volgen stoppen. WingMan verandert die nooit zelf.|Zum Folgen 1× nutzen. Eine andere Simulationsrate kann den Folgeflug beenden. WingMan ändert sie nie selbst.|Utilisez 1× pour le suivi. Changer la vitesse du simulateur peut arrêter le suivi. WingMan ne la modifie jamais.
Return to 1× at 5 NM from the slot.|Ga op 5 NM van je doel terug naar 1×.|Wechsle 5 NM vor dem Ziel zurück auf 1×.|Repassez à 1× à 5 NM de la cible.
time to return to 1×|tijd tot terug naar 1×|Zeit bis zu 1×|temps avant retour à 1×
Stay at 1× for now. To use 2× or 4×, fly straight and level in the same direction, more than 10,000 ft above the ground. You need at least 10 NM to go for 2× or 30 NM for 4×.|Blijf nu op 1×. Voor 2× of 4× vlieg je rechtuit en horizontaal in dezelfde richting, meer dan 10.000 ft boven de grond. Je hebt minstens 10 NM nodig voor 2× en 30 NM voor 4×.|Bleib vorerst bei 1×. Für 2× oder 4× fliege geradeaus auf gleicher Höhe in dieselbe Richtung, über 10.000 ft über Grund. Du brauchst mindestens 10 NM für 2× oder 30 NM für 4×.|Restez à 1×. Pour utiliser 2× ou 4×, volez droit et en palier dans la même direction, à plus de 10 000 ft du sol. Il faut au moins 10 NM pour 2× ou 30 NM pour 4×.
Times are real minutes and seconds. They assume the other pilot stays at 1× and both planes keep flying straight.|De tijd is in echte minuten en seconden. We gaan ervan uit dat de ander op 1× blijft en jullie beiden rechtdoor vliegen.|Die Zeiten sind echte Minuten und Sekunden. Die Rechnung setzt voraus, dass der andere Pilot bei 1× bleibt und beide geradeaus fliegen.|Les durées sont en minutes et secondes réelles. Le calcul suppose que l’autre pilote reste à 1× et que les deux avions volent droit.
Real time to the point where you should return to 1×|Werkelijke tijd tot terugschakelen naar 1×|Echtzeit bis zur Rückkehr zu 1×|Temps réel avant de revenir à 1×
1× in|1× over|1× in|1× dans
Return to 1×|Terug naar 1×|Zurück zu 1×|Retour à 1×
Return to 1× to follow|Ga terug naar 1× om te volgen|Zum Folgen zurück auf 1×|Repassez à 1× pour suivre
To 5 NM before slot|Tot 5 NM voor doel|Bis 5 NM vor Ziel|À 5 NM de la cible
This session|Deze sessie|Diese Sitzung|Cette session
Example session|Voorbeeldsessie|Beispielsitzung|Exemple de session
In position|Op de juiste plek|Auf Position|En position
You are in position when you are within 150 ft of the square and within 50 ft of the chosen height. Time spent circling does not count.|Je bent op je plek binnen 150 ft van het vierkant en 50 ft van de gekozen hoogte. Cirkelen telt niet mee.|Du bist auf Position, wenn du höchstens 150 ft vom Quadrat und 50 ft von der gewählten Höhe entfernt bist. Kreisen zählt nicht mit.|Vous êtes en position à moins de 150 ft du carré et à moins de 50 ft de l’altitude choisie. Le temps en cercle ne compte pas.
Horizontal error · recent samples|Horizontale afwijking · recent|Seitliche Abweichung · zuletzt|Écart horizontal récent
Peak horizontal / vertical|Grootste afwijking vlak / verticaal|Maximum horizontal / vertikal|Maximum horizontal / vertical
Following route / orbiting|Route volgen / cirkelen|Routenflug / Kreisen|Suivi de route / cercles
Interruptions / stops|Onderbrekingen / stops|Pausen / Stopps|Interruptions / arrêts
Last change|Laatste wijziging|Letzte Änderung|Dernier changement
Follow a lead to see accuracy and interruptions.|Volg een piloot om nauwkeurigheid en onderbrekingen te zien.|Folge einem Piloten, um Genauigkeit und Unterbrechungen zu sehen.|Suivez un pilote pour voir la précision et les interruptions.
Cleared on exit.|Gewist bij afsluiten.|Beim Schließen gelöscht.|Effacé à la fermeture.
Guidance|Besturing|Steuerung|Guidage
No reliable slot ETA right now.|Nu geen betrouwbare tijd beschikbaar.|Derzeit keine verlässliche Zeit.|Pas d’estimation fiable pour le moment.
Ground speed · you / lead|Grondsnelheid · jij / leider|Tempo über Grund · du / Leader|Vitesse sol · vous / leader
True track · you / lead|Grondkoers · jij / leider|Kurs über Grund · du / Leader|Route vraie · vous / leader
Height correction|Hoogtecorrectie|Höhenkorrektur|Correction d’altitude
Orbit radius|Cirkelstraal|Kreisradius|Rayon du cercle
Recorded / requested|Opgenomen / gevraagd|Erfasst / gewünscht|Enregistré / demandé
Horizontal time to slot|Tijd tot positie|Zeit bis zur Position|Temps jusqu’à la position
Height time|Tijd tot hoogte|Zeit bis zur Höhe|Temps jusqu’à l’altitude
You can change height and distance at the same time. ETA shows the longer time. ~ means WingMan used the planned climb or descent rate. The time settles over 2 seconds and resets when you move the square.|Je kunt tegelijk van hoogte en afstand veranderen. ETA toont de langste tijd. Bij ~ gebruikt WingMan de geplande stijg- of daalsnelheid. De tijd stabiliseert in 2 seconden en wordt direct herberekend als je het vierkant verplaatst.|Höhe und Abstand können sich gleichzeitig ändern. Die längere Zeit zählt. ~ steht für die geplante Steig- oder Sinkrate. Die Zeit stabilisiert sich in 2 Sekunden. Beim Verschieben des Quadrats wird sie sofort neu berechnet.|Altitude et distance peuvent changer en même temps. Le temps le plus long compte. ~ indique le taux de montée ou de descente prévu. Le temps se stabilise en 2 secondes et se recalcule dès que vous déplacez le carré.
Read flight help|Hulp bij vliegen|Flughilfe öffnen|Lire l’aide au vol
Aircraft & connection|Toestel en verbinding|Flugzeug und Verbindung|Avion et connexion
Simulator|Simulator|Simulator|Simulateur
Adapter|Koppeling|Schnittstelle|Interface
Pilot assistance|Vlieghulp|Flughilfe|Assistance
On request|Op verzoek|Auf Wunsch|Sur demande
Open aircraft details. AP is the autopilot. V/S is vertical speed mode. A dash means no current data.|Open toestelgegevens. AP is de automatische piloot. V/S is de modus voor verticale snelheid. Een streepje betekent dat actuele gegevens ontbreken.|Flugzeugdetails öffnen. AP ist der Autopilot. V/S ist der Modus für die Vertikalgeschwindigkeit. Ein Strich bedeutet, dass aktuelle Daten fehlen.|Ouvrir les détails de l’avion. AP indique le pilote automatique. V/S indique le mode vitesse verticale. Un tiret indique l’absence de données récentes.
Green means on. Red means off. A dash means no current data. These indicators do not change the controls.|Groen is aan. Rood is uit. Een streepje betekent dat actuele gegevens ontbreken. Deze aanduidingen veranderen niets in de cockpit.|Grün bedeutet ein, Rot bedeutet aus. Bei einem Strich fehlen aktuelle Daten. Diese Anzeigen ändern nichts im Cockpit.|Le vert indique un mode actif et le rouge un mode inactif. Un tiret indique l’absence de données récentes. Ces indicateurs ne modifient pas les commandes.
Vertical speed mode|Verticale snelheid (V/S)|Vertikalgeschwindigkeit (V/S)|Mode vitesse verticale
AP master|Hoofdschakelaar AP|AP-Hauptschalter|Interrupteur AP
Connected|Verbonden|Verbunden|Connecté
Suggested speed / heading|Advies snelheid / koers|Vorschlag Tempo / Kurs|Vitesse / cap conseillés
Suggested altitude / V/S|Advies hoogte / V/S|Vorschlag Höhe / V/S|Altitude / V/S conseillées
Lead sample age|Leeftijd meting leider|Alter der Daten|Âge des données
Read only.|Alleen lezen.|Nur lesen.|Lecture seule.
These are suggestions. You decide what to set in the cockpit.|Dit zijn adviezen. Jij bepaalt wat je instelt in de cockpit.|Das sind Vorschläge. Du entscheidest, was du im Cockpit einstellst.|Ce sont des suggestions. Vous choisissez les réglages dans le cockpit.
When following starts, WingMan can turn on the autopilot, arm the autothrottle and select vertical speed. Check all three. You may still need to select speed mode.|Bij de start kan WingMan de automatische piloot (AP) aanzetten, A/T op ARM zetten en V/S kiezen. Controleer alle drie. Soms moet je zelf de snelheidsmodus kiezen.|Beim Start kann WingMan den Autopiloten einschalten, die Schubautomatik vorbereiten und V/S wählen. Prüfe alle drei. Eventuell musst du den Geschwindigkeitsmodus noch wählen.|Au début du suivi, WingMan peut activer le pilote automatique, armer l’automanette et sélectionner la vitesse verticale. Vérifiez les trois. Vous devrez parfois choisir le mode vitesse.
Visible aircraft|Zichtbare toestellen|Sichtbare Flugzeuge|Avions visibles
Active history|Recente metingen|Letzte Messungen|Mesures récentes
Recorded track|Opgenomen route|Aufgezeichnete Route|Trajet enregistré
WingMan looks for nearby planes automatically. It needs a position to follow one.|WingMan zoekt automatisch toestellen in de buurt. Volgen kan zodra hun positie bekend is.|WingMan sucht automatisch nach Flugzeugen in der Nähe. Zum Folgen braucht es eine Position.|WingMan cherche automatiquement les avions proches. Leur position est nécessaire pour les suivre.
Airspeed limits|Snelheidsgrenzen|Geschwindigkeitsgrenzen|Limites de vitesse
Active limit|Actieve limiet|Aktuelle Grenze|Limite active
WingMan uses the speed limit from MSFS when available. In Manual, set knots and Mach separately. WingMan compares them at your air pressure and uses the lower speed. Set minimum speed separately.|WingMan gebruikt de MSFS-limiet als die bekend is. Stel bij Handmatig knopen en Mach apart in. WingMan vergelijkt ze bij de huidige luchtdruk en kiest de laagste snelheid. Stel de minimumsnelheid apart in.|WingMan nutzt das MSFS-Limit, wenn verfügbar. Bei Manuell stellst du Knoten und Mach getrennt ein. WingMan vergleicht sie beim aktuellen Luftdruck und nutzt den niedrigeren Wert. Lege das Minimum separat fest.|WingMan utilise la limite MSFS si elle est disponible. En mode manuel, réglez séparément les nœuds et le Mach. WingMan les compare à la pression actuelle et retient la vitesse la plus basse. Réglez le minimum séparément.
Position · requested / used|Metingen · gevraagd / gebruikt|Messwerte · angefordert / genutzt|Mesures · demandées / utilisées
Speed check|Snelheidscontrole|Geschwindigkeitsprüfung|Contrôle de la vitesse
GS from positions|Grondsnelheid uit posities|Tempo aus Positionen|Vitesse sol d’après les positions
Speed source|Bron van de snelheid|Quelle|Source de la vitesse
WingMan GS|Grondsnelheid via WingMan|Geschwindigkeit über Grund via WingMan|Vitesse sol fournie par WingMan
Position estimate|Berekend uit posities|Aus Positionen berechnet|Calculée à partir des positions
Waiting for motion|Wachten op beweging|Warte auf Bewegung|En attente de mouvement
0.5–2 NM|0,5–2 NM|0,5–2 NM|0,5–2 NM
1 sample|1 meting|1 Messwert|1 mesure
Demo|Voorbeeld|Vorschau|Aperçu
Standard SimConnect|Standaard SimConnect|Standard-SimConnect|SimConnect standard
Last course|Laatste koers|Letzter Kurs|Dernier cap
auto-send|automatisch verzenden|automatisch senden|envoi auto
Recovering airspeed|Snelheid herstellen|Fahrt aufnehmen|Reprise de vitesse
Signal lost. Commands stopped. Waiting for the same lead.|Signaal weg. Opdrachten gestopt. Wachten op dezelfde leider.|Signal verloren. Befehle gestoppt. Warte auf denselben Leader.|Signal perdu. Commandes interrompues. En attente du même leader.
Signal lost. Commands stopped. Resume manually.|Signaal weg. Opdrachten gestopt. Hervat het volgen handmatig.|Signal verloren. Befehle gestoppt. Starte die Verfolgung manuell neu.|Signal perdu. Commandes interrompues. Reprenez le suivi manuellement.
Fresh data from Albatross. Following resumed.|Nieuwe gegevens van Albatross. Volgen hervat.|Neue Daten von Albatross. Verfolgung fortgesetzt.|Nouvelles données d’Albatross. Suivi repris.
Signal restored. Following remains off.|Signaal hersteld. Volgen blijft uit.|Signal wieder da. Verfolgung bleibt aus.|Signal rétabli. Le suivi reste désactivé.
Commands stopped.|Opdrachten gestopt.|Befehle gestoppt.|Commandes interrompues.
AP not confirmed. Check cockpit.|AP niet bevestigd. Controleer de cockpit.|AP nicht bestätigt. Prüfe das Cockpit.|AP non confirmé. Vérifiez le poste de pilotage.
AT not confirmed. Check cockpit.|A/T niet bevestigd. Controleer de cockpit.|A/T nicht bestätigt. Prüfe das Cockpit.|A/T non confirmé. Vérifiez le poste de pilotage.
VERTICAL not confirmed. Check cockpit.|V/S niet bevestigd. Controleer de cockpit.|V/S nicht bestätigt. Prüfe das Cockpit.|V/S non confirmé. Vérifiez le poste de pilotage.
Waiting for VERTICAL|Wachten op de V/S-modus|Warte auf V/S-Modus|En attente du mode V/S
Waiting for AT|Wachten op A/T|Warte auf A/T|En attente de l’A/T
waiting for V/S|wachten op V/S|warte auf V/S|en attente du mode V/S
Waiting for valid ground speed from MSFS|Wacht op grondsnelheid|Warte auf gültige Geschwindigkeit über Grund von MSFS|En attente d’une vitesse sol valide de MSFS
Waiting for valid ground track from MSFS|Wacht op grondkoers|Warte auf gültigen Kurs über Grund von MSFS|En attente d’une route sol valide de MSFS
Waiting for valid indicated airspeed from MSFS|Wacht op IAS|Warte auf gültige IAS von MSFS|En attente d’une IAS valide de MSFS
Waiting for valid vertical speed from MSFS|Wacht op V/S|Warte auf gültige Vertikalgeschwindigkeit von MSFS|En attente d’une vitesse verticale valide de MSFS
Waiting for valid heading from MSFS|Wacht op koers|Warte auf gültigen Steuerkurs von MSFS|En attente d’un cap valide de MSFS
Preparing formation follow|Volgen in formatie voorbereiden|Formationsflug wird vorbereitet|Préparation du vol en formation
Lead stopped sharing|De leider deelt geen vluchtgegevens meer|Der Leader teilt keine Flugdaten mehr|Le leader ne partage plus ses données de vol
Lead disconnected|Verbinding met de leider verbroken|Verbindung zum Leader getrennt|Leader déconnecté
Lead is paused or not at 1x simulation speed|De leider heeft de sim gepauzeerd of vliegt niet op 1×|Der Leader pausiert oder fliegt nicht mit 1×|Le simulateur du leader est en pause ou n’est pas à 1×
Previous lead did not become available after the update|De vorige leider is na de update niet beschikbaar gekomen|Der bisherige Leader war nach dem Update nicht verfügbar|Le leader précédent n’est pas redevenu disponible après la mise à jour
Aircraft changed after the update — select the lead again|Toestel gewijzigd na de update. Kies de leider opnieuw.|Flugzeug nach dem Update gewechselt. Wähle den Leader erneut.|Avion changé après la mise à jour. Sélectionnez à nouveau le leader.
Could not start following — resolve the displayed condition and try again|Volgen lukt nog niet. Los het getoonde probleem op en probeer opnieuw.|Verfolgung nicht möglich. Behebe das angezeigte Problem und versuche es erneut.|Suivi impossible. Corrigez le problème indiqué et réessayez.
Stop the camera experiment before engaging|Stop eerst de cameratest|Beende zuerst den Kameratest|Arrêtez d’abord le test de la caméra
Review speed limits for this aircraft, then enable Follow user|Controleer de snelheidsgrenzen voor dit toestel en klik op Volgen|Prüfe die Geschwindigkeitsgrenzen und klicke auf Folgen|Vérifiez les limites de vitesse de cet avion, puis cliquez sur Suivre
Right offset resumes when following.|De zijdelingse afstand wordt hersteld bij het volgen.|Beim Folgen gilt wieder der seitliche Abstand.|Le décalage latéral sera rétabli à la reprise du suivi.
Circle IAS {} kt is capped at {} kt.|De cirkelsnelheid van {} kt wordt begrensd op {} kt.|Die Kreisfluggeschwindigkeit von {} kt wird auf {} kt begrenzt.|La vitesse en cercle de {} kt est limitée à {} kt.
FCU readback|FCU-gegevens|FCU-Rückmeldung|Lecture du FCU
FCU readback expired|FCU-gegevens verouderd|FCU-Rückmeldung veraltet|Données du FCU périmées
Unsupported FCU control|FCU-bediening niet ondersteund|FCU-Bedienung nicht unterstützt|Commande FCU non prise en charge
Release the FCU button first|Laat eerst de FCU-knop los|Lass zuerst die FCU-Taste los|Relâchez d’abord le bouton du FCU
Release FCU button|Laat de FCU-knop los|Lass die FCU-Taste los|Relâchez le bouton du FCU
MSFS speed limit|Snelheidsgrens van MSFS|MSFS-Geschwindigkeitsgrenze|Limite de vitesse de MSFS
MSFS traffic|MSFS-verkeer|MSFS-Verkehr|Trafic MSFS
Downloading SimConnect...|SimConnect downloaden…|SimConnect wird heruntergeladen…|Téléchargement de SimConnect…
SimConnect installed.|SimConnect is geïnstalleerd.|SimConnect wurde installiert.|SimConnect est installé.
SimConnect {} downloaded and verified. It is available the next time WingMan starts.|SimConnect {} is gedownload en gecontroleerd. Het is beschikbaar bij de volgende start van WingMan.|SimConnect {} wurde heruntergeladen und geprüft. Es ist beim nächsten Start von WingMan verfügbar.|SimConnect {} a été téléchargé et vérifié. Il sera disponible au prochain démarrage de WingMan.
WebView2 unavailable. Using basic controls.|WebView2 is niet beschikbaar. De basisbediening is actief.|WebView2 nicht verfügbar. Einfache Bedienung ist aktiv.|WebView2 est indisponible. Les commandes de base sont actives.
Preview only|Alleen voorbeeld|Nur Vorschau|Aperçu uniquement
Connected to MSFS|Verbonden met MSFS|Mit MSFS verbunden|Connecté à MSFS
Disconnected from MSFS|Geen verbinding met MSFS|Verbindung zu MSFS getrennt|Déconnecté de MSFS
Connected to WingMan Server|Verbonden met de WingMan-server|Mit dem WingMan-Server verbunden|Connecté au serveur WingMan
Connecting to WingMan Server|Verbinden met de WingMan-server|Verbindung zum WingMan-Server wird hergestellt|Connexion au serveur WingMan
Cannot form a follow loop; choose an aircraft ahead of you|Een volgkring is niet mogelijk. Kies een toestel voor je.|Eine Verfolgung im Kreis ist nicht möglich. Wähle ein Flugzeug vor dir.|Suivi en boucle impossible. Choisissez un avion devant vous.
Selected lead is not sharing|De gekozen leider deelt geen vluchtgegevens|Der gewählte Leader teilt keine Flugdaten|Le leader sélectionné ne partage pas ses données
Relay closed the connection|De server heeft de verbinding verbroken|Der Server hat die Verbindung getrennt|Le serveur a fermé la connexion
Server pilot limit reached|De server heeft het maximumaantal piloten bereikt|Der Server ist voll|Le nombre maximal de pilotes est atteint
Connection lost: {}|Verbinding verbroken · {}|Verbindung getrennt · {}|Connexion perdue · {}
Minimize|Minimaliseren|Minimieren|Réduire
Close WingMan|WingMan sluiten|WingMan schließen|Fermer WingMan
Restore preview|Voorbeeld herstellen|Vorschau wiederherstellen|Rétablir l’aperçu
1× in {}|1× over {}|1× in {}|1× dans {}
Radius {} NM|Straal {} NM|Radius {} NM|Rayon de {} NM
{} ft above lead ground|{} ft boven de grond onder de leider|{} ft über Grund beim Leader|{} ft au-dessus du sol sous le leader
Altitude capped at {} ft; requested height is unreachable|Hoogte begrensd op {} ft. De gekozen hoogte is onbereikbaar.|Höhe auf {} ft begrenzt. Die gewählte Höhe ist nicht erreichbar.|Altitude limitée à {} ft. La hauteur choisie est inaccessible.
{} command not confirmed — aircraft may require a custom interface or pilot changed the selector|Geen bevestiging voor {}. Mogelijk is een speciale koppeling nodig of is de instelling handmatig gewijzigd.|Keine Bestätigung für {}. Möglicherweise ist eine spezielle Schnittstelle nötig oder die Einstellung wurde manuell geändert.|Commande non confirmée pour {}. L’avion peut exiger une interface spéciale ou le réglage a été modifié manuellement.
vs|V/S|V/S|V/S
Max IAS {} kt|Max. IAS {} kt|Max. IAS {} kt|IAS max. {} kt
Max Mach {}|Max. Mach {}|Max. Mach {}|Mach max. {}
Load a flight in MSFS 2024.|Laad een vlucht in MSFS 2024.|Lade einen Flug in MSFS 2024.|Chargez un vol dans MSFS 2024.
Unwritten diagnostic parts. Save a local copy.|Niet alle gegevens zijn opgeslagen. Bewaar een lokale kopie.|Einige Daten wurden nicht gespeichert. Speichere eine lokale Kopie.|Certaines données n’ont pas été enregistrées. Conservez une copie locale.
Window layout|Vensterindeling|Fensteransicht|Affichage
Full|Volledig|Vollständig|Complet
Narrow|Smal|Schmal|Étroit
Pilots|Piloten|Piloten|Pilotes
Back|Terug|Zurück|Retour
Previous page|Vorige pagina|Vorherige Seite|Page précédente
Next page|Volgende pagina|Nächste Seite|Page suivante
App|App|App|Appli
Show the pilot list and the radar side by side.|Toon de pilotenlijst en de radar naast elkaar.|Zeige die Pilotenliste und das Radar nebeneinander.|Affichez la liste des pilotes et le radar côte à côte.
Keep the radar. Click Pilots to pick a different lead.|Houd de radar in beeld. Klik op Piloten om een andere leider te kiezen.|Das Radar bleibt sichtbar. Klicke auf Piloten, um einen anderen Leader zu wählen.|Gardez le radar à l’écran. Cliquez sur Pilotes pour changer de leader.
Show the flight status and pilot instructions in a small window.|Toon de vluchtstatus en aanwijzingen in een klein venster.|Zeige Flugstatus und Hinweise in einem kleinen Fenster.|Affichez l’état du vol et les consignes dans une petite fenêtre.
Name|Naam|Name|Nom
Position smoothing|Positie dempen|Positionsglättung|Lissage de position
Position history|Positiemetingen|Positionsverlauf|Historique de position
Speed from positions|Snelheid uit posities|Tempo aus Positionen|Vitesse calculée
WingMan uses fewer positions up close to react faster. Farther away, it uses more to smooth out small jumps.|Dichtbij gebruikt WingMan minder metingen om sneller te reageren. Verder weg gebruikt het meer metingen om kleine sprongen te dempen.|In der Nähe nutzt WingMan weniger Messwerte, um schneller zu reagieren. In der Ferne glätten mehr Messwerte kleine Sprünge.|De près, WingMan utilise moins de mesures pour réagir vite. De loin, il en utilise plus pour atténuer les petits sauts.
At 10 updates per second it uses 3 positions up to 0.5 NM, 5 up to 2 NM, 8 up to 10 NM and 12 beyond. It uses fewer in turns or with slower updates.|Bij 10 metingen per seconde gebruikt WingMan 3 posities tot 0,5 NM, 5 tot 2 NM, 8 tot 10 NM en daarna 12. In bochten of bij tragere updates gebruikt het er minder.|Bei 10 Messungen pro Sekunde nutzt WingMan 3 Positionen bis 0,5 NM, 5 bis 2 NM, 8 bis 10 NM und darüber 12. In Kurven oder bei langsameren Daten nutzt es weniger.|À 10 mesures par seconde, WingMan utilise 3 positions jusqu’à 0,5 NM, 5 jusqu’à 2 NM, 8 jusqu’à 10 NM et 12 au-delà. Il en utilise moins en virage ou si les données arrivent moins vite.
Ready|Klaar|Bereit|Prêt
Confirmed|Bevestigd|Bestätigt|Confirmé
Waiting for relay|Wachten op server|Warte auf Server|En attente du serveur
Waiting for compatible relay|Wachten op geschikte server|Warte auf kompatiblen Server|En attente d’un serveur compatible
Waiting for stable ping|Wachten op stabiele ping|Warte auf stabilen Ping|En attente d’un ping stable
Check local storage|Controleer schijfruimte|Speicherplatz prüfen|Vérifiez le stockage
Queue full · recording paused|Wachtrij vol · opname gepauzeerd|Speicher voll · Aufnahme pausiert|File pleine · enregistrement en pause
Offline preview|Offline voorbeeld|Offline-Vorschau|Aperçu hors ligne
Set pilot name to connect|Vul je pilootnaam in|Pilotennamen eingeben|Saisissez votre nom de pilote
Automatic sharing|Automatisch verzenden|Automatischer Versand|Envoi automatique
Recording and sharing options|Opnemen en delen|Aufnahme und Versand|Enregistrement et envoi
Selected-value readback unavailable.|Ingestelde waarden niet beschikbaar.|Eingestellte Werte nicht verfügbar.|Réglages du cockpit indisponibles.
You cannot follow yourself.|Je kunt jezelf niet volgen.|Du kannst dir nicht selbst folgen.|Vous ne pouvez pas vous suivre.
No data|Geen gegevens|Keine Daten|Aucune donnée
Live|Live|Live|En direct
In app|In app|In App|En ligne
Connected to WingMan. No live position available.|Online, geen positie|Online, keine Position|En ligne, sans position
Unavailable|Niet beschikbaar|Nicht verfügbar|Indisponible
Unknown|Onbekend|Unbekannt|Inconnu
Available|Beschikbaar|Verfügbar|Disponible
Following|Volgen|Folgeflug|Suivi
Lead data|Gegevens leider|Leader-Daten|Données du leader
Speed limit|Snelheidsgrens|Geschwindigkeitsgrenze|Limite de vitesse
Offline demo|Offline voorbeeld|Offline-Demo|Démo hors ligne
Joining formation|Formatie innemen|Formation einnehmen|Mise en formation
Turn|Bocht|Kurve|Virage
Waiting for positions|Wachten op posities|Warte auf Positionen|En attente de positions
Demo only. No connection to MSFS.|Voorbeeld zonder MSFS-verbinding.|Vorschau ohne Verbindung zu MSFS.|Aperçu sans connexion à MSFS.
Stop commands. Leave selectors unchanged.|Stop opdrachten. Laat de instellingen staan.|Befehle stoppen. Einstellungen beibehalten.|Arrêter les commandes. Garder les réglages.
Stop following before changing lead|Stop het volgen om een andere leider te kiezen|Beende zuerst den Folgeflug|Arrêtez le suivi avant de changer de leader
Lead locked|Leider vergrendeld|Leader gesperrt|Leader verrouillé
When following starts, WingMan can turn on the autopilot, arm the autothrottle and select vertical speed. Check your cockpit.|Bij de start kan WingMan de automatische piloot (AP) aanzetten, A/T op ARM zetten en V/S kiezen. Controleer je cockpit.|WingMan kann beim Start den Autopiloten einschalten, die Schubautomatik vorbereiten und V/S wählen. Prüfe das Cockpit.|WingMan peut activer le pilote automatique, armer l’automanette et sélectionner la vitesse verticale. Vérifiez le cockpit.
At or below {} ft above the ground, the other pilot triggers a clockwise circle. WingMan uses the ground under that plane to set your height.|Vliegt de ander op of onder {} ft boven de grond? Dan cirkel je rechtsom. WingMan gebruikt de grond onder dat toestel als referentie voor je hoogte.|Fliegt der andere Pilot auf oder unter {} ft über Grund, kreist du rechtsherum. Der Boden unter seinem Flugzeug dient als Höhenbezug.|Si le leader vole à {} ft du sol ou plus bas, vous tournez à droite en cercle. WingMan utilise le sol sous son avion pour régler votre altitude.
Resume above {} ft AGL when the other plane has a clear direction and moves faster than 40 knots. WingMan needs its height above ground (AGL). Watch for hills on your route.|Je volgt weer zodra de ander hoger vliegt dan {} ft AGL, een vaste koers heeft en sneller gaat dan 40 knopen. AGL is de hoogte boven de grond. Let op heuvels.|Der Folgeflug geht weiter, wenn der Leader über {} ft über Grund mit klarem Kurs und mehr als 40 Knoten fliegt. Seine Höhe über Grund (AGL) muss bekannt sein. Achte auf Hügel.|Le suivi reprend au-dessus de {} ft du sol si le leader suit une direction claire à plus de 40 nœuds. Sa hauteur au-dessus du sol (AGL) doit être connue. Surveillez le relief.
Resume above {} ft AGL|Hervat boven {} ft AGL|Weiter über {} ft AGL|Reprise au-dessus de {} ft AGL
Minimum IAS must be below {} kt|Minimale IAS moet lager zijn dan {} kt|Minimale IAS muss unter {} kt liegen|L’IAS minimale doit être inférieure à {} kt
Lead {} ft AGL|Leider {} ft AGL|Leader {} ft AGL|Leader à {} ft AGL
{} ft left|{} ft links|{} ft links|{} ft à gauche
{} ft right|{} ft rechts|{} ft rechts|{} ft à droite
{} ft below|{} ft lager|{} ft tiefer|{} ft plus bas
{} ft above|{} ft hoger|{} ft höher|{} ft plus haut
{} samples|{} metingen|{} Messwerte|{} mesures
{} s at {} Hz|{} s bij {} Hz|{} s bei {} Hz|{} s à {} Hz
{} sent|{} verzonden|{} gesendet|{} envois
{} waiting|{} in wachtrij|{} ausstehend|{} en attente
{} network pauses|{} netwerkpauzes|{} Netzwerkpausen|{} pauses réseau
{} missed|{} gemist|{} verpasst|{} manqués
Retrying in {} s|Opnieuw over {} s|Neuer Versuch in {} s|Nouvel essai dans {} s
Closing {} ft/s|Inloop {} ft/s|Näherung {} ft/s|Approche {} ft/s
Opening {} ft/s|Uitloop {} ft/s|Abstand +{} ft/s|Écart +{} ft/s
Position {}|Positie {}|Position {}|Position {}
Height {}|Hoogte {}|Höhe {}|Hauteur {}
Flight details · {}|Vluchtgegevens · {}|Flugdetails · {}|Détails du vol · {}
Formation · {}|Formatie · {}|Formation · {}|Formation · {}
Following route · {}|Route volgen · {}|Routenflug · {}|Suivi de route · {}
Read only · {}|Alleen lezen · {}|Nur lesen · {}|Lecture seule · {}
Waiting for {}|Wachten op {}|Warte auf {}|En attente de {}
Following {}|Volgt {}|Folge {}|Suivi de {}
Circling {}|Cirkelen om {}|Kreise um {}|Cercle autour de {}
Holding position with {}|Positie houden bij {}|Halte Position bei {}|Maintien de position avec {}
Widened to {} NM|Vergroot tot {} NM|Erweitert auf {} NM|Élargi à {} NM
MSFS limit|MSFS-limiet|MSFS-Grenze|Limite MSFS
IAS limit|IAS-limiet|IAS-Grenze|Limite IAS
Mach limit|Mach-limiet|Mach-Grenze|Limite Mach
Manual limit|Ingestelde limiet|Manuelle Grenze|Limite manuelle
Fallback limit|Reservelimiet|Ersatzgrenze|Limite par défaut
Lead at centre, your aircraft {} away. Outer ring {} NM.|Leider in het midden, je toestel op {} afstand. Buitenring {} NM.|Leader in der Mitte, dein Flugzeug ist {} entfernt. Außenring {} NM.|Leader au centre, votre avion à {}. Cercle extérieur à {} NM.
Recent horizontal error, scale 0 to {} feet|Recente horizontale afwijking van 0 tot {} ft|Letzte horizontale Abweichung von 0 bis {} ft|Écart horizontal récent de 0 à {} ft
Aircraft selectors: {}|Cockpitinstellingen · {}|Cockpitwerte · {}|Réglages du cockpit · {}
Speed disagreement|Snelheden wijken af|Widersprüchliche Fahrtwerte|Vitesses incohérentes
Lead speed mismatch|Snelheid leider onzeker|Tempo unklar (Leader)|Vitesse du leader incertaine
The lead reports a different ground speed than their positions show. Your speed can differ. ETA is paused.|De gemelde grondsnelheid van de leider wijkt af van wat zijn posities laten zien. Jij mag sneller of langzamer vliegen. De aankomsttijd is tijdelijk onbekend.|Die gemeldete Geschwindigkeit des Leaders über Grund weicht von seinen Positionsdaten ab. Du darfst schneller oder langsamer fliegen. Die Ankunftszeit ist vorerst unbekannt.|La vitesse sol annoncée par le leader diffère de celle calculée à partir de ses positions. Votre vitesse peut être différente. L’heure d’arrivée est temporairement indisponible.
Lead · reported / calculated|Leider · gemeld / berekend|Leader · gemeldet / berechnet|Leader · annoncée / calculée
In orbit|In cirkel|Im Kreis|En cercle
Over 24 hours|Meer dan 24 uur|Über 24 Stunden|Plus de 24 heures
Waiting|Wachten|Warten|En attente
Stale|Verouderd|Veraltet|Ancien
experimental|experimenteel|experimentell|expérimental
Unsupported PMDG|Niet-ondersteund PMDG-toestel|PMDG nicht unterstützt|PMDG non pris en charge
All autopilot outputs are off|Alle AP-functies uit|Alle AP-Ausgaben sind aus|Toutes les commandes AP sont désactivées
Waiting for telemetry from the same WingMan pilot|Wacht op dezelfde piloot|Warte auf Daten desselben Piloten|En attente des données du même pilote
Waiting for aircraft identification|Toestel herkennen…|Warte auf Flugzeugerkennung|Identification de l’avion en cours
Waiting for own-aircraft telemetry|Wacht op vluchtgegevens|Warte auf eigene Flugdaten|En attente de vos données de vol
Waiting for valid on-ground status from MSFS|Wacht op grondstatus|Warte auf Bodenstatus von MSFS|En attente de l’état au sol de MSFS
Waiting for valid height above ground from MSFS|Wacht op hoogte (AGL)|Warte auf Höhe über Grund von MSFS|En attente de la hauteur au-dessus du sol de MSFS
Waiting for valid own-aircraft position from MSFS|Wacht op je positie|Warte auf eigene Position von MSFS|En attente de votre position dans MSFS
Waiting for cockpit confirmation|Wacht op bevestiging cockpit|Warte auf Bestätigung im Cockpit|En attente de confirmation du cockpit
Waiting for AP data|Wacht op AP-gegevens|Warte auf AP-Daten|Attente des données du PA
No 737 MCP data|Geen MCP-data van 737|Keine 737-MCP-Daten|MCP du 737 indisponible
PMDG? Check data sharing.|PMDG? Controleer datadeling.|PMDG? Datenfreigabe prüfen.|PMDG ? Vérifiez le partage.
PMDG 737 cockpit data|Cockpitgegevens van de PMDG 737|Cockpitdaten der PMDG 737|Données du cockpit du PMDG 737
WingMan needs cockpit data to control the autopilot in your PMDG 737. Other apps on this PC will also be able to read it.|WingMan heeft cockpitgegevens nodig om de automatische piloot van je PMDG 737 aan te sturen. Ook andere apps op deze pc kunnen die gegevens dan lezen.|WingMan benötigt Cockpitdaten, um den Autopiloten deiner PMDG 737 zu steuern. Auch andere Apps auf diesem PC können die Daten dann lesen.|WingMan a besoin des données du cockpit pour contrôler le pilote automatique de votre PMDG 737. Les autres applications de ce PC pourront aussi les lire.
Allow WingMan to enable cockpit data sharing?|Mag WingMan het delen van cockpitgegevens aanzetten?|Darf WingMan die Cockpitdaten freigeben?|Autoriser WingMan à activer le partage des données du cockpit ?
Finish your flight, then restart MSFS to use the new setting.|Je kunt je vlucht afmaken. Start MSFS daarna opnieuw om de wijziging te activeren.|Du kannst deinen Flug beenden. Starte MSFS danach neu, damit die Änderung wirksam wird.|Vous pouvez terminer votre vol. Redémarrez ensuite MSFS pour appliquer la modification.
Not now|Nu niet|Jetzt nicht|Pas maintenant
Enable sharing|Delen aanzetten|Freigabe aktivieren|Activer le partage
Cockpit data sharing enabled.|Het delen van cockpitgegevens staat aan.|Die Cockpitdaten sind freigegeben.|Le partage des données du cockpit est activé.
The setting takes effect the next time you load the 737.|De wijziging gaat in zodra je de 737 weer laadt.|Die Änderung gilt, sobald du die 737 wieder lädst.|Le réglage prendra effet au prochain chargement du 737.
Could not confirm the change. Close MSFS and reopen WingMan to try again.|WingMan kon de wijziging niet bevestigen. Sluit MSFS en open WingMan opnieuw om het nog eens te proberen.|Änderung nicht bestätigt. Schließe MSFS und öffne WingMan erneut, um es noch einmal zu versuchen.|Modification non confirmée. Fermez MSFS et rouvrez WingMan pour réessayer.
Load this 737 once. WingMan will check again when PMDG creates its settings file.|Laad deze 737 één keer. WingMan controleert de instellingen zodra PMDG het bestand aanmaakt.|Lade diese 737 einmal. WingMan prüft die Einstellungen, sobald PMDG die Datei anlegt.|Chargez ce 737 une fois. WingMan vérifiera les réglages dès que PMDG aura créé le fichier.
Cannot read 737_Options.ini. Check the file after closing MSFS.|WingMan kan 737_Options.ini niet lezen. Sluit MSFS en controleer het bestand.|737_Options.ini kann nicht gelesen werden. Schließe MSFS und prüfe die Datei.|Impossible de lire 737_Options.ini. Fermez MSFS et vérifiez le fichier.
WingMan cannot read the 737 panel. For PMDG, enable SDK data sharing and restart MSFS after the flight.|WingMan kan het paneel van de 737 niet uitlezen. Zet bij PMDG het delen van SDK-gegevens aan en herstart MSFS na de vlucht.|WingMan kann das 737-Panel nicht auslesen. Aktiviere bei PMDG die SDK-Datenfreigabe und starte MSFS nach dem Flug neu.|WingMan ne peut pas lire le panneau du 737. Pour PMDG, activez le partage des données du SDK et redémarrez MSFS après le vol.
Waiting for a valid guidance solution|Wacht op stuurgegevens|Warte auf gültige Steuerdaten|En attente d’un guidage valide
Check stall warning, AP controls and selector readback.|Controleer de overtrekwaarschuwing, de AP en de ingestelde waarden.|Prüfe Überziehwarnung, AP und eingestellte Werte.|Vérifiez l’alerte de décrochage, le pilote automatique et les réglages.
FCU data unavailable|Geen FCU-gegevens|Keine FCU-Daten|Données FCU indisponibles
Select HDG / V/S instead of TRK / FPA|Kies HDG / V/S in plaats van TRK / FPA|Wähle HDG / V/S statt TRK / FPA|Choisissez HDG / V/S au lieu de TRK / FPA
Select speed on the FCU|Kies de snelheid op de FCU|Wähle die Geschwindigkeit am FCU|Sélectionnez la vitesse sur le FCU
Select heading on the FCU|Kies de koers op de FCU|Wähle den Kurs am FCU|Sélectionnez le cap sur le FCU
Choose 100 ft increments on the FCU|Kies stappen van 100 ft op de FCU|Wähle 100-ft-Schritte am FCU|Choisissez des pas de 100 ft sur le FCU
Aircraft changed. Start again.|Toestel gewijzigd. Start opnieuw.|Flugzeug gewechselt. Starte erneut.|Avion changé. Recommencez.
Cockpit mode changed. Start again.|Cockpitmodus gewijzigd. Start opnieuw.|Cockpitmodus geändert. Starte erneut.|Mode du cockpit modifié. Recommencez.
PMDG SDK data unavailable — reload the aircraft after enabling data broadcast|Geen PMDG-gegevens. Zet gegevensdeling aan en laad het toestel opnieuw.|Keine PMDG-Daten. Aktiviere die Datenübertragung und lade das Flugzeug neu.|Données PMDG absentes. Activez la diffusion et rechargez l’avion.
Autopilot readback unavailable|AP niet uitleesbaar|Autopilotwerte nicht lesbar|Impossible de lire les valeurs du pilote automatique
Confirm AP and autothrottle arm before continuing|Controleer AP en zet A/T op ARM|Prüfe den AP und stelle die Schubautomatik auf ARM|Vérifiez le pilote automatique et armez l’automanette
PMDG speed window is blank — select a speed mode first|Snelheidsvenster leeg. Kies eerst een snelheidsmodus.|PMDG-Geschwindigkeitsfenster leer. Wähle einen Geschwindigkeitsmodus.|Fenêtre de vitesse vide. Choisissez un mode vitesse.
Automatic PMDG height matching requires CMD A or CMD B engaged|Hoogte volgen? Zet CMD A of CMD B aan|Für die Höhenanpassung CMD A oder CMD B einschalten|Activez CMD A ou CMD B pour suivre l’altitude
Automatic height matching requires the aircraft autopilot engaged|Hoogte volgen? Zet de AP aan|Schalte für die Höhenanpassung den Autopiloten ein|Activez le pilote automatique pour suivre l’altitude
Select V/S or altitude hold in the aircraft, or uncheck automatic V/S|Kies V/S of ALT HOLD in het toestel of zet automatische V/S uit|Wähle V/S oder ALT HOLD oder schalte die automatische V/S aus|Choisissez V/S ou ALT HOLD ou désactivez la V/S automatique
Invalid speed selector readback|Ingestelde snelheid ongeldig|Ungültige Sollgeschwindigkeit|Vitesse sélectionnée invalide
Invalid autopilot selector data|Ongeldige AP-instellingen|Ungültige AP-Werte|Réglages AP invalides
Unsupported PMDG family. Select the 737 NG3 adapter aircraft.|Dit PMDG-type wordt niet ondersteund. Kies de 737 NG3.|Dieses PMDG-Modell wird nicht unterstützt. Wähle die 737 NG3.|Modèle PMDG non pris en charge. Choisissez le 737 NG3.
Requires unpaused flight at 1× simulation rate|Hervat de simulatie op 1×|Setze die Simulation mit 1× fort|Reprenez la simulation à 1×
Choose outputs and valid limits|Kies wat je wilt aansturen en stel geldige grenzen in|Wähle die Steuerung und gültige Grenzen|Choisissez les commandes et des limites valides
Own telemetry delayed|Vluchtgegevens vertraagd|Eigene Flugdaten verzögert|Vos données de vol sont en retard
Take off and climb to at least 500 ft above ground before following|Klim eerst tot 500 ft AGL|Steige vor dem Folgen auf mindestens 500 ft über Grund|Montez à au moins 500 ft du sol avant le suivi
Climb to at least 500 ft above ground before following (currently {} ft)|Klim tot 500 ft AGL (nu {} ft)|Steige auf mindestens 500 ft über Grund (jetzt {} ft)|Montez à au moins 500 ft du sol (actuellement {} ft)
Following requires indicated airspeed of at least 20 kt (currently {} kt)|Volgen kan vanaf 20 kt IAS (nu {} kt)|Zum Folgen sind mindestens 20 kt IAS nötig (jetzt {} kt)|Il faut au moins 20 kt IAS pour suivre (actuellement {} kt)
Target data delayed or unavailable|Geen actuele gegevens van de leider|Daten des Leaders verspätet oder nicht verfügbar|Données du leader en retard ou indisponibles
Filtering multiplayer position anomaly|Afwijkende positie gefilterd|Unplausible Position wird gefiltert|Filtrage d’une position anormale
Altitude circling requires height data from a WingMan lead|Voor cirkelen op hoogte zijn hoogtegegevens van een WingMan-leider nodig|Zum Kreisen sind Höhendaten des WingMan-Leaders nötig|Le vol en cercle exige la hauteur d’un leader WingMan
Lead height unavailable: update the lead's WingMan or disable altitude circling|Hoogte onbekend. Laat de leider WingMan bijwerken of zet cirkelen uit.|Höhe fehlt. Aktualisiert WingMan beim Leader oder schaltet das Kreisen aus.|Hauteur inconnue. Mettez WingMan à jour chez le leader ou désactivez les cercles.
Lead is on the ground: set Above to a positive height to circle|De leider staat op de grond. Kies een positieve hoogte om te cirkelen.|Der Leader ist am Boden. Wähle zum Kreisen eine positive Höhe.|Le leader est au sol. Choisissez une hauteur positive pour tourner.
Acquiring target flight motion|Beweging leider bepalen|Erfasse Bewegung des Leaders|Calcul du mouvement du leader
Target beyond 100 NM|Leider verder dan 100 NM|Leader weiter als 100 NM entfernt|Leader à plus de 100 NM
Building route|Route opbouwen|Route aufbauen|Construction de la route
Building lead route|Route van leider opbouwen|Route des Leaders aufbauen|Enregistrement de la route du leader
ENGAGED — updating selected outputs|Actief · gekozen functies aansturen|Aktiv · gewählte Werte werden angepasst|Actif · réglages sélectionnés en cours
ENGAGED|Actief|Aktiv|Actif
FOLLOW|Volgen|Folgen|Suivi
CIRCLE|Cirkelen|Kreisen|Cercle
CAPTURE|Aansluiten|Aufholen|Rapprochement
AHEAD HOLD|Koers houden|Kurs halten|Maintien du cap
Climb stopped: simulator stall warning|Klim gestopt wegens overtrekwaarschuwing|Steigflug wegen Überziehwarnung beendet|Montée arrêtée pour alerte de décrochage
Descent paused to protect the configured maximum speed|Daling gepauzeerd om de maximumsnelheid te bewaken|Sinkflug pausiert, um die Höchstgeschwindigkeit einzuhalten|Descente suspendue pour respecter la vitesse maximale
Climb paused at the minimum airspeed margin|Klim gepauzeerd bij de minimumsnelheid|Steigflug nahe Mindestgeschwindigkeit pausiert|Montée suspendue près de la vitesse minimale
Climb paused while airspeed recovers|Klim gepauzeerd tot de snelheid herstelt|Steigflug pausiert, bis die Fahrt wieder zunimmt|Montée suspendue le temps de reprendre de la vitesse
Climb rate reduced while airspeed recovers|Klim verminderd om snelheid terug te winnen|Steigrate reduziert, um Fahrt aufzunehmen|Montée ralentie pour reprendre de la vitesse
DATA HOLD — climb stopped on simulator stall warning|Gegevens vertraagd. Klim gestopt wegens overtrekwaarschuwing.|Daten verzögert. Steigflug wegen Überziehwarnung beendet.|Données en attente. Montée arrêtée pour alerte de décrochage.
DATA HOLD — MCP values frozen while target motion recovers|Gegevens vertraagd. MCP-instellingen blijven staan.|Daten verzögert. MCP-Werte bleiben unverändert.|Données en attente. Les valeurs MCP restent inchangées.
Guidance inputs unavailable|Stuurgegevens ontbreken|Steuerdaten fehlen|Données de guidage absentes
Lead changed course sharply. Holding course; reposition if the lead does not return ahead.|De leider draaide scherp. Je houdt koers. Kies opnieuw positie als de leider niet voor je terugkomt.|Der Leader hat stark gedreht. Kurs wird gehalten. Positioniere dich neu, falls er nicht wieder vorausfliegt.|Le leader a viré brusquement. Cap maintenu. Replacez-vous s’il ne repasse pas devant.
Holding course and easing speed until the lead is ahead again.|Koers houden en snelheid minderen tot de leider weer voorligt.|Kurs halten und Tempo senken, bis der Leader wieder vorne ist.|Cap maintenu et vitesse réduite jusqu’au retour du leader devant vous.
Circling clockwise at {} NM radius.|Rechtsom cirkelen met een straal van {} NM.|Rechtskreis mit {} NM Radius.|Cercle à droite de {} NM de rayon.
Wind is too strong to circle at this speed; raise Minimum IAS|Te veel wind om te cirkelen. Verhoog de minimale IAS.|Wind zu stark zum Kreisen. Erhöhe die minimale IAS.|Vent trop fort pour tourner. Augmentez l’IAS minimale.
No updates found. WingMan {} is up to date.|Geen updates. WingMan {} is de nieuwste versie.|Keine Updates. WingMan {} ist aktuell.|Aucune mise à jour. WingMan {} est à jour.
Version {} is available.|Versie {} is beschikbaar.|Version {} ist verfügbar.|La version {} est disponible.
Update check: {}|Updatecontrole · {}|Updateprüfung · {}|Vérification · {}
Update|Update|Update|Mise à jour
Dev queue|Dev-wachtrij|Dev-Warteschlange|File du mode dev
Storage full or unavailable. New measurements paused. Check Dev mode.|Opslag vol of niet beschikbaar. Opname gepauzeerd. Controleer Dev-modus.|Speicher voll oder nicht verfügbar. Aufnahme pausiert. Prüfe den Dev-Modus.|Stockage plein ou inaccessible. Enregistrement suspendu. Vérifiez le mode dev.
Local queue over 75%. Check the relay connection.|Wachtrij meer dan 75% vol. Controleer je verbinding.|Speicher zu über 75 % belegt. Prüfe die Verbindung.|File remplie à plus de 75 %. Vérifiez la connexion.
Invalid limits: keep minimum IAS below maximum. Previous settings remain in use.|De minimale IAS moet lager zijn dan de maximale. Vorige instellingen blijven van kracht.|Die minimale IAS muss unter dem Maximum liegen. Die bisherigen Werte bleiben gültig.|L’IAS minimale doit être inférieure au maximum. Les réglages précédents restent actifs.
Lead subscription interrupted|Verbinding met de leider onderbroken|Verbindung zum Leader unterbrochen|Liaison avec le leader interrompue
Lead telemetry unavailable|Geen gegevens van de leider|Keine Daten vom Leader|Données du leader indisponibles
WingMan connection lost|Verbinding met WingMan verbroken|WingMan-Verbindung verloren|Connexion WingMan perdue
Runtime selected for next launch.|SimConnect gekozen voor de volgende start.|SimConnect für den nächsten Start ausgewählt.|SimConnect sélectionné pour le prochain démarrage.
Checking the WingMan server for updates.|WingMan zoekt naar updates.|WingMan sucht nach Updates.|WingMan recherche les mises à jour.
Verified update will restart WingMan when ready.|WingMan start opnieuw zodra de update klaar is.|WingMan startet neu, sobald das Update bereit ist.|WingMan redémarrera dès que la mise à jour sera prête.
Continuing from the last known lead data.|Verder met de laatst bekende gegevens van de leider.|Weiter mit den letzten Daten des Leaders.|Poursuite avec les dernières données du leader.
Last known data|Laatst bekende gegevens|Letzte bekannte Daten|Dernières données connues
LAST KNOWN DATA|Laatst bekende gegevens|Letzte bekannte Daten|Dernières données connues
{}s old|{} s oud|{} s alt|il y a {} s
holding circle centre|middelpunt vasthouden|Kreismitte halten|centre du cercle maintenu
projecting last course/speed; altitude held|laatste koers en snelheid geschat, hoogte vasthouden|letzter Kurs und Tempo geschätzt, Höhe gehalten|derniers cap et vitesse extrapolés, altitude maintenue
Minimum IAS is at or above the current maximum ({} kt)|Minimale IAS is minstens het huidige maximum ({} kt)|Minimale IAS erreicht oder überschreitet das Maximum ({} kt)|L’IAS minimale atteint ou dépasse le maximum ({} kt)
Your minimum IAS {} kt prevents further slowdown; you may overtake.|Je minimale IAS van {} kt verhindert verder vertragen. Je kunt inhalen.|Deine Mindest-IAS von {} kt verhindert weiteres Abbremsen. Du könntest überholen.|Votre IAS minimale de {} kt empêche de ralentir davantage. Vous risquez de dépasser le leader.
Aircraft or speed mode changed — review and re-engage|Toestel of snelheidsmodus gewijzigd. Controleer en start opnieuw.|Flugzeug oder Geschwindigkeitsmodus geändert. Prüfen und neu starten.|Avion ou mode vitesse modifié. Vérifiez et relancez le suivi.
Aircraft, target or speed mode changed — enable Follow user again|Toestel, leider of snelheidsmodus gewijzigd. Kies opnieuw Volgen.|Flugzeug, Leader oder Geschwindigkeitsmodus geändert. Wähle erneut Folgen.|Avion, leader ou mode vitesse modifié. Cliquez à nouveau sur Suivre.
{} reached. The lead is still pulling away.|{} bereikt. De leider loopt nog uit.|{} erreicht. Der Abstand wächst weiter.|{} atteint. Le leader s’éloigne encore.
{} did not confirm V/S mode|{} heeft V/S niet bevestigd|{} hat V/S nicht bestätigt|{} n’a pas confirmé le mode V/S
Circling clockwise at {} NM radius (requested {}); widened for speed/wind.|Rechtsom met straal {} NM (gevraagd {}). Vergroot wegens snelheid of wind.|Rechtskreis mit {} NM Radius (gewünscht {}). Wegen Tempo oder Wind erweitert.|Cercle à droite de {} NM (demande de {}). Rayon élargi pour la vitesse ou le vent.
Pilot name changed. Reconnecting.|Pilootnaam gewijzigd. Opnieuw verbinden.|Name geändert. Verbinde erneut.|Nom modifié. Reconnexion.
Automatic resume cancelled.|Automatisch hervatten geannuleerd.|Automatische Fortsetzung abgebrochen.|Reprise automatique annulée.
Following stopped by pilot.|Piloot heeft het volgen gestopt.|Folgeflug vom Piloten beendet.|Suivi arrêté par le pilote.
Following stopped. No further commands.|Volgen gestopt. Geen verdere opdrachten.|Folgeflug beendet. Keine weiteren Befehle.|Suivi arrêté. Aucune autre commande.
Formation saved for this session.|Formatie voor deze sessie opgeslagen.|Formation für diese Sitzung gespeichert.|Formation enregistrée pour cette session.
Your aircraft is followable.|Anderen kunnen je volgen.|Andere können dir folgen.|Les autres peuvent vous suivre.
Sharing off. Observer position still sent to the relay.|Delen uit. De server krijgt nog wel je positie.|Freigabe aus. Deine Position geht weiterhin an den Server.|Partage désactivé. Le serveur reçoit toujours votre position.
Auto at 10 Hz. Range is the distance between aircraft.|Auto bij 10 Hz. Afstand tussen de toestellen.|Automatik bei 10 Hz. Abstand zwischen den Flugzeugen.|Mode auto à 10 Hz. Distance entre les avions.
Up to 0.5 NM|Tot 0,5 NM|Bis 0,5 NM|Jusqu’à 0,5 NM
Over 10 NM|Boven 10 NM|Über 10 NM|Plus de 10 NM
Auto aims for 1.1 s, minimum 3 samples, maximum 5 in turns. A 10% margin prevents frequent switching.|Auto gebruikt ongeveer 1,1 s, minstens 3 metingen en maximaal 5 in bochten. Een marge van 10% voorkomt vaak wisselen.|Auto nutzt etwa 1,1 s und mindestens 3 Messwerte, in Kurven höchstens 5. 10 % Spielraum vermeiden häufige Wechsel.|Le mode auto vise 1,1 s et au moins 3 mesures, au maximum 5 en virage. Une marge de 10 % évite les changements fréquents.
Nearby traffic updates at about 1 Hz. Follow a WingMan pilot in this demo to see 10 Hz.|Verkeer in de buurt ververst ongeveer elke seconde. Volg in dit voorbeeld een WingMan-piloot voor 10 Hz.|Naher Verkehr wird etwa jede Sekunde aktualisiert. Folge in der Demo einem WingMan-Piloten für 10 Hz.|Le trafic proche est actualisé chaque seconde environ. Suivez un pilote WingMan dans cet aperçu pour voir 10 Hz.
Active ceiling|Actieve bovengrens|Aktuelle Obergrenze|Plafond actif
MSFS supplies the upper speed limit when available. This example uses a 320 kt redline minus 3 kt. Minimum IAS is a pilot setting. A reliable lower tape limit is not always available.|MSFS geeft waar mogelijk de bovengrens. Hier is dat 320 kt min 3 kt. Kies de minimale IAS zelf. De ondergrens is niet altijd bekend.|MSFS liefert das Maximum, wenn verfügbar. Hier sind es 320 kt minus 3 kt. Wähle die minimale IAS selbst. Die Untergrenze ist nicht immer bekannt.|MSFS fournit la limite haute si possible. Ici, elle vaut 320 kt moins 3 kt. Réglez l’IAS minimale. La limite basse n’est pas toujours connue.
Manual maximum uses the lower of your IAS and Mach caps at current pressure. In this example atmosphere, Mach {} equals about {} kt IAS. Changing one cap leaves the other intact.|Handmatig gebruikt de laagste grens van IAS en Mach bij de huidige druk. Hier komt Mach {} overeen met ongeveer {} kt IAS. Beide zijn apart instelbaar.|Manuell nutzt die niedrigere Grenze aus IAS und Mach beim aktuellen Luftdruck. Hier entspricht Mach {} etwa {} kt IAS. Beide Werte sind unabhängig.|Le mode manuel utilise la plus basse des limites IAS et Mach à la pression actuelle. Ici, Mach {} vaut environ {} kt IAS. Les deux limites sont indépendantes.
Engaged|Actief|Aktiv|Actif
Autothrottle|Automatische gashendel|Schubautomatik|Automanette
Armed|Gereed|Bereit|Armée
Selected speed|Ingestelde snelheid|Gewählte Geschwindigkeit|Vitesse choisie
Selected heading|Ingestelde koers|Gewählter Kurs|Cap choisi
Selected altitude|Ingestelde hoogte|Gewählte Höhe|Altitude choisie
Selected V/S|Ingestelde V/S|Gewählte V/S|V/S choisie
Requested outputs|Gekozen functies|Gewählte Funktionen|Commandes choisies
None|Geen|Keine|Aucune
Relay round trip|Reactietijd server|Serverlaufzeit|Temps aller-retour
speed|snelheid|Tempo|vitesse
heading|koers|Kurs|cap
altitude|hoogte|Höhe|altitude
Armed does not confirm active speed control. WingMan leaves AP master and autothrottle to you. Escape stops further commands while the app has focus.|Gereed betekent niet dat de snelheid al geregeld wordt. Bedien AP en A/T zelf. Druk in WingMan op Esc om opdrachten te stoppen.|Bereit bedeutet noch keine aktive Geschwindigkeitsregelung. Du bedienst AP und Schubautomatik selbst. Esc stoppt Befehle im aktiven Fenster.|Armée ne veut pas dire que la vitesse est régulée. Vous gérez le pilote automatique et l’automanette. Échap arrête les commandes dans la fenêtre active.
List updates|Lijstverversing|Listenaktualisierung|Actualisation de liste
MSFS scan|MSFS-scan|MSFS-Suche|Recherche MSFS
Every 5 s|Elke 5 s|Alle 5 s|Toutes les 5 s
Lead source|Bron van leider|Datenquelle|Source du leader
MSFS auto-scan includes AI and multiplayer. Following needs a position.|MSFS zoekt automatisch naar AI en spelers. Volgen vereist een positie.|MSFS sucht nach KI und Spielern. Zum Folgen ist eine Position nötig.|MSFS cherche les avions IA et les joueurs. Le suivi exige une position.
Select WingMan’s client DLL in the desktop app. This preview loads or changes no files.|Kies de DLL in de Windows-app. Dit voorbeeld opent of wijzigt geen bestanden.|Wähle die DLL in der Windows-App. Die Vorschau lädt oder ändert keine Dateien.|Sélectionnez la DLL dans l’application Windows. Cet aperçu ne charge ni ne modifie aucun fichier.
MSFS scan complete. Two local contacts.|MSFS-scan gereed. Twee toestellen gevonden.|MSFS-Suche fertig. Zwei Flugzeuge gefunden.|Recherche MSFS terminée. Deux avions trouvés.
Update completed in the demo. No files changed.|Voorbeeldupdate voltooid. Geen bestanden gewijzigd.|Demo-Update abgeschlossen. Keine Dateien geändert.|Simulation de mise à jour terminée. Aucun fichier modifié.
Waiting to resume|Wachten op hervatten|Warte auf Fortsetzung|En attente de reprise
No further commands; last selected values and pilot modes retained|Geen nieuwe opdrachten. De laatste waarden en modi blijven staan.|Keine weiteren Befehle. Werte und Modi bleiben erhalten.|Aucune autre commande. Les réglages et modes sont conservés.
Automatic resume disabled; enable Follow user to follow again|Auto-hervatten uit. Klik op Volgen om weer te volgen.|Automatische Fortsetzung aus. Klicke erneut auf Folgen.|Reprise auto désactivée. Cliquez sur Suivre pour reprendre.
Stop following {} before switching leads.|Stop eerst met het volgen van {}.|Beende zuerst den Folgeflug hinter {}.|Arrêtez d’abord de suivre {}.
Runtime selected. It will be used the next time WingMan starts.|SimConnect wordt bij de volgende start gebruikt.|SimConnect wird beim nächsten Start verwendet.|SimConnect sera utilisé au prochain démarrage.
Could not remove queued parts. Check local storage.|Wachtrij wissen mislukt. Controleer de schijf.|Löschen fehlgeschlagen. Prüfe den lokalen Speicher.|Impossible de vider la file. Vérifiez le stockage local.
Identity changed. Choose a lead again.|Identiteit gewijzigd. Kies opnieuw een leider.|Identität geändert. Wähle den Leader erneut.|Identité modifiée. Choisissez à nouveau un leader.
Select a pilot|Kies een piloot|Pilot wählen|Choisissez un pilote
Checking|Controleren|Prüfung|Vérification
Update failed. WingMan keeps running; Check for updates to retry.|Bijwerken mislukt. WingMan blijft actief. Klik op Updates zoeken om het opnieuw te proberen.|Update fehlgeschlagen. WingMan läuft weiter. Klicke zum Wiederholen auf Updates suchen.|Échec de la mise à jour. WingMan reste actif. Cliquez sur Vérifier les mises à jour pour réessayer.
`}
})();
