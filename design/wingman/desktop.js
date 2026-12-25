'use strict';
const etaClock=new Formation.EtaClock();
const etaGate=new Formation.ReadingGate(),trendGate=new Formation.ReadingGate(),forecastGate=new Formation.ReadingGate();
const send=(action,value=null)=>window.chrome.webview.postMessage({action,value});
const safe=value=>{const el=document.createElement('span');el.textContent=value??'—';return el.innerHTML};
// The pilot list, tracking panel and live ground diagram use the same status.
const GroundView=(()=>{
  const operations=[[128,'Pushback'],[256,'Loading bags'],[512,'Unloading bags'],[16,'Boarding'],[32,'Disembarking'],
    [64,'Refueling'],[1024,'Catering'],[2048,'De-icing'],[4096,'Cleaning'],[8192,'Water service'],
    [16384,'Lavatory service'],[4,'Jetway moving'],[8,'Moving stairs'],[131072,'GPU service']];
  const colors={'Baggage carts':'#e9ad45','Stairs':'#57bfff','Loaders':'#b89aff','Buses':'#62d4bb',
    'Passengers':'#ffd57b','Ground crew':'#98d89d','Baggage and equipment':'#d0b4ea',
    'Power units':'#f28866','Fuel trucks':'#e08ab2','Catering trucks':'#3cb9c9','Tugs':'#8ca2bc','Service vehicles':'#acc979'};
  const tr=k=>Languages.translate(k);
  const checks={checking:'Checking…',noSim:'Waiting for MSFS',notFound:'Not detected',stopped:'Couatl stopped',
    idle:'Waiting for GSX',unreachable:'No reply',incomplete:'No valid data',incompatible:'Update GSX Pro',ready:'Data received'};
  function advice(d){
    if(d.rejected)return 'MSFS could not show some models. Check GSX Pro in the FSDT Installer.';
    if(d.models===false)return 'For 3D vehicles, install GSX Pro with the FSDT Installer. The map works without it.';
    if(d.linked===false)return 'Check the GSX Pro link to MSFS in the FSDT Installer.';
    if(d.state==='unreachable')return 'Check Remote control server in GSX settings.';
    if(d.state==='stopped')return 'Start Couatl for MSFS or check the FSDT Installer.';
    if(d.state==='incomplete'||d.state==='incompatible')return 'Check for GSX Pro updates in the FSDT Installer.';
    return '';
  }
  function diagnostics(){
    const box=$('gsxStatus'),d=live?.gsx;
    if(!box||!d||!$('dialog').open)return;
    const status=tr(checks[d.state]||checks.checking)+(d.state==='ready'?' · '+d.milliseconds+' ms':'');
    const linked=live.drawnGround>0?'In use':d.linked?'Linked to MSFS':d.models?'Link not found':d.models===false?'Not detected':'Checking…';
    const hint=advice(d);
    for(const [id,value] of [['gsxStatus',status],['modelStatus',tr(linked)],['gsxAdvice',tr(hint)]])
      if($(id).textContent!==value)text(id,value);
    $('gsxAdvice').hidden=!hint;
  }
  function showChecks(){
    show('Traffic diagnostics',pair('Visible aircraft',live.rows.length)+
      pair('Relay',safe($('relay').querySelector('span').textContent||'—'))+pair('Active history',sampleCount(live.samples))+pair('Recorded track',live.routeLength.toFixed(2)+' NM')+
      '<p>WingMan looks for nearby planes automatically. It needs a position to follow one.</p>'+
      pair('Couatl · GSX','<span id="gsxStatus" data-verbatim>…</span>')+
      pair('GSX vehicles','<span id="modelStatus" data-verbatim>…</span>')+'<small id="gsxAdvice" data-verbatim></small>');
    diagnostics();
    if(isNative)send('checkGsx');
  }
  function describe(g){
    const moving=g.speed>=1.5;
    const place=g.flags&128?'Pushback':moving?'Taxiing':g.flags&65536?'At gate':g.flags&32768?'Parked':'Stopped';
    // Older senders can set both cargo bits. Do not invent a direction.
    const flags=(g.flags&768)===768?g.flags&~768:g.flags;
    const activities=operations.filter(([flag,name])=>(flags&flag)&&name!==place).map(([,name])=>name);
    if(flags&2)activities.push('Jetway attached');
    return {place,activities,stand:!moving&&g.stand?g.stand:''};
  }
  function row(el,s){
    if(s.cached){
      el.querySelectorAll('small')[1].textContent=tr(s.status);
      el.title=s.name+' · '+tr(s.distance?'Last known position. Waiting for new data.':'Waiting for data');
    }
    if(!s.ground)return;
    const {place,activities,stand}=describe(s.ground);
    const labels=el.querySelectorAll('small');
    labels[1].textContent=tr(s.ground.held?(s.cached?s.status:'Last known'):place);
    if(activities.length)labels[0].textContent=tr(activities[0])+(activities.length>1?' +'+(activities.length-1):'');
    el.title=[s.name,s.model,s.ground.held?tr('Last known'):'',tr(place),stand,...activities.map(tr)].filter(Boolean).join(' · ');
  }
  function map(g){
    const d=Math.max(380,...g.objects.concat(g.jets).map(o=>Math.max(Math.abs(o.x),Math.abs(o.y))));
    const k=85/d;
    const doors=g.doors||[],angle=g.heading*Math.PI/180;
    const point=p=>[(p.side*Math.cos(angle)+p.forward*Math.sin(angle))*k/10,
      (p.side*Math.sin(angle)-p.forward*Math.cos(angle))*k/10];
    const body=g.jets.map(j=>{
      const x=j.x*k,y=-j.y*k,connected=j.stage===7;
      const door=doors.find(p=>p.index===j.door),end=door?point(door):[0,0];
      return '<path d="M'+x+' '+y+' L'+end.join(' ')+'" stroke="var(--cyan)" stroke-width="5" '+(connected?'':'stroke-dasharray="4 4"')+'/>'+
        '<circle cx="'+x+'" cy="'+y+'" r="4" fill="var(--cyan)"/>';
    }).join('');
    const marks=doors.map(p=>{
      const [x,y]=point(p),state=p.open<0?'?':p.open+'%';
      const title=tr('Door index')+' '+p.index+' · '+state;
      return '<circle cx="'+x+'" cy="'+y+'" r="'+(p.open>0?3.2:2.1)+'" stroke="var(--panel)" stroke-width=".8" fill="'+
        (p.open>0?'#29ce86':p.open<0?'#e7ac39':'var(--sub)')+'"><title>'+safe(title)+'</title></circle>';
    }).join('');
    const dots=g.objects.map(o=>{
      const cart=o.kind==='Baggage carts';
      if(o.kind==='Passengers'||o.kind==='Ground crew')
        return '<g transform="translate('+o.x*k+' '+(-o.y*k)+')"><title>'+safe(tr(o.kind))+'</title><circle r="2" fill="'+colors[o.kind]+'" stroke="var(--panel)" stroke-width=".45"/></g>';
      return '<g transform="translate('+o.x*k+' '+(-o.y*k)+') rotate('+o.h+')"><title>'+safe(tr(o.kind))+'</title>'+
        '<rect x="-2.6" y="-4" width="5.2" height="8" rx="1" stroke="var(--panel)" stroke-width=".6" fill="'+colors[o.kind]+'"/>'+
        (cart?'':'<path d="M-1.6 -2H1.6" stroke="#13263b" stroke-width="1.1"/>')+'</g>';
    }).join('');
    return '<svg class="rampMap" viewBox="-182 -99 364 198" aria-hidden="true">'+
      '<g fill="none" stroke="var(--rule)"><circle r="85"/><circle r="43" stroke-dasharray="2 3"/><path d="M-153 0H153 M0 -85V85"/></g>'+
      '<g font-size="10" fill="var(--sub)"><text x="-4" y="-87">N</text><text x="128" y="88">'+Math.round(d/10)+' m</text></g>'+body+
      '<path transform="rotate('+g.heading+') scale('+Math.max(.38,Math.min(1.2,k*4))+')" fill="var(--ink)" stroke="var(--panel)" d="M0 -43 Q5 -40 4 -11 L36 7 V13 L4 5 L3 29 L13 35 V39 L0 36 L-13 39 V35 L-3 29 L-4 5 L-36 13 V7 L-4 -11 Q-5 -40 0 -43"/>'+dots+marks+'</svg>';
  }
  function diagram(s){
    if(!s?.ground)return '<p>Ground data unavailable.</p>';
    const g=s.ground,{place,activities,stand}=describe(g);
    const counts=new Map();
    for(const o of g.objects)counts.set(o.kind,(counts.get(o.kind)||0)+1);
    const badges=[...counts].map(([key,n])=>'<span><i style="background:'+colors[key]+'"></i>'+safe(tr(key))+' <b>'+n+'</b></span>').join('');
    const status=activities.slice();
    const measured=(g.doors||[]).filter(p=>p.open>=0);
    const doorBadge=measured.length?'<span><i style="background:#29ce86"></i>'+safe(tr('Open doors'))+' <b>'+
      measured.filter(p=>p.open>0).length+'/'+measured.length+'</b></span>':'';
    if(g.flags&1)status.push('External power available');
    if(g.jets.length&&status.includes('Jetway attached'))status.splice(status.indexOf('Jetway attached'),1);
    const jets=g.jets.map(j=>'<span>'+safe(tr(j.stage===7?'Jetway attached at pilot':j.stage<=3?'Connecting':'Disconnecting'))+
      (j.door>=0?' · '+safe(tr('Door index'))+' '+j.door:'')+(j.local&&!g.held?' · '+safe(tr(j.local)):'')+'</span>').join('');
    return '<div class="pair"><b data-verbatim>'+safe(s.name)+'</b><span>'+safe(tr(g.held?'Last known':place))+(stand?' · '+safe(stand):'')+'</span></div>'+
      (status.length?'<p>'+status.map(k=>safe(tr(k))).join(' · ')+'</p>':'')+map(g)+
      (badges||jets||doorBadge?'<div class="rampItems">'+doorBadge+badges+jets+'</div>':'')+
      '<small>North up. Aircraft and jetways are schematic. Missing models appear here only.</small>';
  }
  const selected=()=>live?.rows.find(r=>r.key===live.selectedKey&&r.ground);
  const aircraft=()=>live?.rows.find(r=>r.key===live.selectedKey);
  function exterior(s){
    const v=s?.exterior;
    if(!Array.isArray(v)||v.length!==14||s.cached)return '<p>'+safe(tr('Waiting for data'))+'</p>';
    const panel=s.lightPanel|0,fenix=(panel>>>16)===1,ng=(panel>>>16)===2;
    const lamps=['NAV','BEACON','LANDING','TAXI','STROBE','RECOG','WING','LOGO'];
    if(ng||fenix)lamps[5]='TURN OFF';
    if(fenix){lamps[3]='NOSE';lamps[7]='NAV & LOGO'}
    const lights=lamps.map((name,i)=>{
      let on=(v[0]&(1<<(i<5?i:i+1)))!==0,known=v[0]!==9999,label='';
      if(i===5&&(ng||fenix)){
        known=true;
        const sides=ng?panel&3:(panel>>10)&1;
        on=sides!==0;
        if(ng&&on)label=['','L','R','L + R'][sides];
      }
      if(fenix&&i===3)label=['','TAXI','T.O.'][(panel>>4)&3];
      if(fenix&&i===4&&((panel>>6)&3)===1)label='AUTO';
      if(fenix&&i===7){const nav=(panel>>2)&3;on=nav!==0;label=nav?String(nav):''}
      return '<span class="'+(known&&on?'lit':'')+'">'+name+'<b>'+safe(label||(known?tr(on?'On':'Off'):'—'))+'</b></span>';
    }).join('');
    const reading=i=>v[i]===9999?'—':i<10?v[i]+'%':(v[i]/10).toFixed(1)+'°';
    const row=(name,...indices)=>pair(safe(tr(name)),indices.map(reading).join(' / '));
    const needle=shift=>{const n=(panel>>shift)&63;return n<=40?n:'—'};
    const le=ng&&(panel&12)?pair('LE FLAPS',(panel&4)?'TRANSIT':'EXT'):
      fenix&&v[4]>0&&v[4]<=100&&v[6]===0&&v[7]===0?pair(safe(tr('Slats · L / R')),'— / —'):row('Slats · L / R',6,7);
    return '<strong>'+safe(s.name)+'</strong><div class="exteriorLights">'+lights+'</div>'+
      (ng?pair(safe(tr('Flap gauges · L / R')),needle(4)+' / '+needle(10)):'')+
      row('Gear · nose / left / right',1,2,3)+row('Flaps · L / R',4,5)+le+
      row('Spoilers · L / R',8,9)+row('Ailerons · L / R',10,11)+row('Elevator',12)+row('Rudder',13)+
      '<small>'+safe(tr(fenix?'Fenix light switches. AUTO depends on flight phase.':ng?'PMDG flap indicators and turnoff switches. Other values from MSFS.':'Reported by MSFS. Some add-ons use custom systems.'))+'</small>';
  }
  const detail=$('target-detail');
  function showExterior(){
    const s=aircraft();
    if(!s?.exterior||s.cached)return;
    show('Aircraft status','<div id="airframe" data-verbatim>'+exterior(s)+'</div>');
  }
  detail.onclick=showExterior;
  detail.onkeydown=e=>{
    if((e.key==='Enter'||e.key===' ')&&detail.tabIndex===0){e.preventDefault();showExterior()}
  };
  function open(){
    const s=selected();if(!s)return false;
    show('Ground services','<div id="ramp"></div><label class="rampToggle"><input type="checkbox" id="ramp3d">Show vehicles in MSFS</label><small id="rampHelp"></small>');
    $('ramp3d').onchange=()=>send('groundVisuals',$('ramp3d').checked);
    refresh(s);return true;
  }
  function refresh(s){
    if(!$('dialog').open||!$('ramp'))return;
    $('ramp').innerHTML=diagram(s);
    $('ramp3d').checked=live.groundVisuals&&!live.options.observeOnly;
    $('ramp3d').disabled=live.options.observeOnly;
    const drawn=s?.ground?.drawn??live.drawnGround;
    const hint=live.gsx&&(live.gsx.rejected||live.gsx.linked===false)&&!drawn?advice(live.gsx):'';
    text('rampHelp',live.options.observeOnly?'Read only is on. Vehicles appear in WingMan only.':
      !live.groundVisuals?'Map only':hint||(s?.ground?.distant&&!drawn?'Vehicles appear within 2.5 NM.':tr('Visible in MSFS')+' · '+drawn));
  }
  function render(){
    diagnostics();
    const pilot=aircraft(),enabled=!!pilot?.exterior&&!pilot.cached;
    if(enabled){
      detail.setAttribute('role','button');detail.tabIndex=0;
      detail.title=tr('Aircraft status');
    }else if(detail.hasAttribute('role')){
      detail.removeAttribute('role');detail.removeAttribute('tabindex');detail.removeAttribute('title');
    }
    if($('dialog').open&&$('airframe')){
      const body=exterior(pilot);
      if($('airframe').innerHTML!==body)$('airframe').innerHTML=body;
    }
    if(live?.target?.cached){
      text('target-detail',tr(live.target.cacheStatus||(live.target.lastDistance?'Last known':'Waiting for data')));
      text('distance',live.target.lastDistance||'—');text('miniRange',live.target.lastDistance||'—');
      text('miniEta',tr(live.target.cacheStatus||'Last known'));
    }
    if($('dialog').open&&$('ramp')&&!selected())$('ramp').innerHTML=diagram(null);
    const s=selected();refresh(s);
    $('times').setAttribute('aria-label',s?'Ground services':'Explain this ETA');
    if(!s)return;
    const g=s.ground,{place,activities,stand}=describe(g);
    text('etaTitle',tr(g.held?'Last known':'Ground speed'));text('eta',g.speed.toFixed(0)+' kt');
    $('times').replaceChildren(...activities.slice(0,2).map((name,i)=>{
      const el=document.createElement('span');el.textContent=tr(name)+(i===1&&activities.length>2?' +'+(activities.length-2):'');return el;
    }));
    $('vector').style.display='none';
    text('trendRate',tr(place)+(stand?' · '+stand:''));text('trendProjection','›');
    for(const id of ['times','trend','etaDetail'])$(id).title='Ground services';
    text('miniEta',tr(g.held?(s.cached?s.status:'Last known'):activities[0]||place));
  }
  return {row,render,open,describe,diagram,showChecks,diagnostics};
})();
const explain={
  'Not lined up yet':'At your current speed and direction you would pass beside the square. ETA returns when you line up.',
  'Route not started':'Start a preview or follow the lead to record the route.',
  'Gap not closing':'The gap is shrinking by less than 2 ft per second or is getting wider. Compare both ground speeds.',
  'Leaving slot':'You are moving away from the square. Check your speed and heading.',
  'Height not closing':'You are still too high or too low. Check the set altitude and climb or descent rate.',
  'Lead turning':'The other pilot is turning. Wait for a new time.',
  'Lead speed mismatch':'The lead reports a different ground speed than their positions show. Your speed can differ. ETA is paused.',
  'Recording route':'WingMan needs more of the route before it can keep that distance.',
  'Waiting for track':'Waiting for the other pilot’s direction and speed.',
  'Climb paused':'WingMan slows your climb to help you regain speed.',
  'Altitude limit':'That height is above your limit or the aircraft limit.',
  'Passing through':'You are passing the square at a different speed or angle.',
  'Ahead hold':'The lead is behind you. Check the current guidance status before changing course.'
};
function extras(s,g,p){
  const row=live?live.rows.find(r=>r.key===live.selectedKey):{star:s.src===wing?!!fleet[picked].star:null};
  $('favorite').hidden=row?.star==null;
  $('favorite').setAttribute('aria-pressed',!!row?.star);
  text('favorite',row?.star?'★':'☆');
  $('favorite').title=row?.star?'Remove from favourites':'Add to favourites';
  text('slotLabel',s.orbit?'Orbit':routeMode&&!live?.routeFallback?'Route':'Slot');
  $('observeOnly').disabled=mode!=='idle';
  $('assist').disabled=mode!=='idle'||yes('observeOnly');
  $('assist').title='When following starts, WingMan can turn on the autopilot, arm the autothrottle and select vertical speed. Check your cockpit.';
  $('holdLast').disabled=yes('autoResume')||routeMode;
  if($('holdLast').disabled)$('holdLast').checked=false;
  const rate=live?live.simRate:s.rate??1;
  text('simRate',rate==null?'—':rate+'×');
  $('simRate').classList.toggle('warn',rate!=null&&rate!==1);
  $('times').title=(latest.etaSettling?'Waiting for steady measurements.':explain[g?.reason]||'How is the arrival time calculated?')+' Click for details.';
  $('etaDetail').title=$('times').title;
  if(s.rate!=null&&s.rate!==1)$('etaDetail').title=$('times').title='Real time to the point where you should return to 1×';
}
$('favorite').onclick=()=>{
  if(live)return send('favorite',live.selectedKey);
  fleet[picked].star=!fleet[picked].star;drawList();render();
};
const openPresets=$('presets').onclick;
$('presets').onclick=()=>{
  openPresets();
  $('body').insertAdjacentHTML('afterbegin','<div class="pathChoice"><button id="directMode">Formation</button><button id="pathMode">Follow route</button></div><p id="pathInfo"></p>');
  function updatePath(){
    for(const id of ['directMode','pathMode']){
      $(id).disabled=mode!=='idle';
      $(id).setAttribute('aria-pressed',(id==='pathMode')===routeMode);
      $(id).onclick=()=>{routeMode=id==='pathMode';render();if(live)saveOptions();updatePath()};
    }
    text('pathInfo',(routeMode?'Follow the same turns. Behind sets the distance along the route. Height follows the other pilot’s current height.':'Keep your place as the other pilot turns.')+
      (mode!=='idle'?' Stop following to change mode.':''));
  }
  updatePath();
};
function refreshRecorder(){
  if(!live||!$('recordedAircraft'))return;
  const enabled=live.options.dev,auto=live.automaticParts;
  text('recordedAircraft',enabled?live.aircraft:'Dev mode off');
  text('panelData',enabled?(live.panelFresh?'Receiving':'Waiting for panel'):'—');
  text('reportSize',live.reports+' / '+live.events+(live.rolling?' · rolling':''));
  text('reportUpload',live.clearingParts?'Clearing queue':enabled?live.partStatus:'Off');
  $('saveReport').disabled=!enabled||!live.reports;
  $('queueRow').hidden=!auto;
  if(auto)text('queueSummary',live.sentParts+' sent · '+live.pendingParts+' waiting · '+live.queuedKiB+' KiB'+
    (live.pingMs==null?'':' · '+Math.round(live.pingMs)+' ms')+
    (live.pingPauses?' · '+live.pingPauses+' network pauses':'')+
    (live.missedRows?' · '+live.missedRows+' missed':''));
}
$('devHelp').onclick=()=>{
  show('Dev mode',
  (live?pair('Aircraft','<span id="recordedAircraft"></span>')+pair('Panel data','<span id="panelData"></span>')+
    pair('Local samples / events','<span id="reportSize"></span>')+pair('Sharing','<span id="reportUpload"></span>')+
    '<div id="queueRow" hidden><p id="queueSummary" role="status"></p></div>':'<p>Preview only. No data leaves this page.</p>')+
  '<p>Dev mode sends flight data to the developer. It stays on after updates and on your next flight. You can fly alone.</p>'+
  '<p>Live traffic comes first. If the connection slows down, uploads wait. They speed up when you park.</p>'+
  '<p>Offline? WingMan keeps up to 128 MiB and retries later. When full, recording pauses. Turning Dev mode off deletes unsent data.</p>'+
  '<p>Reports leave out names, pilot IDs, GPS positions and IP addresses. The web server logs your connection IP separately. Reports expire after 14 days.</p>'+
  '<details><summary>What is recorded?</summary><p>WingMan records your aircraft type, version, settings, flight data, nearby aircraft movement, commands, responses, delays and errors. On the ground it includes GSX status, jetway movement, relative door position and object counts. No log files are sent.</p><p>Optional copies cover up to 2 hours of recent samples and stay on your PC.</p></details>'+
  (live?'<button id="saveReport" class="choice" type="button">Save recent samples locally</button>':''));
  if(live){
    refreshRecorder();
    $('saveReport').onclick=()=>send('saveReport');
  }
};
const readHelp='<p><b>You fly.</b> WingMan shows you which settings to use. It does not move the controls.</p>'+
  '<p>Pick a pilot. Click <b>Preview flight</b>.</p><p>Look below the button for speed, heading, altitude and climb or descent rate. For example, 250 knots and 270° means fly west at 250 knots.</p>'+
  '<p>Click <b>AP</b> next to Relay for more details. A grey dash means the reading is missing.</p>'+
  '<p>To let WingMan fly, stop the preview, turn off Read only and click <b>Follow user</b>.</p>'+
  '<p>Read only resets when you close WingMan. You can use Dev mode without it.</p>';
$('readHelp').onclick=()=>show('Read only',readHelp);
$('help').onclick=()=>{
  show('Flight help',
  '<p><b>Who is flying?</b> Check the status beside the button. In Read only, you fly.</p>'+
  '<details><summary>How to use Read only</summary>'+readHelp+'</details>'+
  '<p>The flashing red label shows the next cockpit step. Green means confirmed. Auto means WingMan is handling it.</p>'+
  '<details><summary>PMDG 737 · Cockpit controls</summary><p>With VNAV active and the speed window blank, press SPD INTV to show the speed. Before leaving LNAV, set HDG to your current heading, then press HDG SEL.</p>'+
  '<p>On the 737, V/S can switch off as you reach the selected altitude. Check the flight modes on the primary flight display before pressing V/S.</p></details>'+
  '<p>Blue is the pilot you follow. Yellow is you. The square is where you want to be (your slot). The open circle shows where you may be in 10 seconds.</p>'+
  '<p>Click <b>ETA</b> to see how long it may take. A missing time does not mean following stopped.</p>'+
  '<p>Click the gap below the ETA for details. A dash means the estimate is unavailable. Check the status beside the follow button to see who is flying.</p>'+
  '<p>Open <b>Formation</b> and choose <b>Follow route</b> to fly the same turns. Click a slider and use the arrow keys for small changes. Press 0 to centre a slider.</p>'+
  '<p>With WingMan active, press <b>Esc</b> to stop following. Check the autopilot, throttle and climb rate. Their settings stay in place.</p>'+
  '<button class="choice" id="devDetails">About Dev mode</button>');
  $('devDetails').onclick=$('devHelp').onclick;
};
$('simRate').onclick=()=>{
  const {s,g,p}=latest;
  const choices=Formation.catchUp(s,g,p,live?live.ownAgl:14000);
  show('Simulation rate · Real time',pair('Current rate',$('simRate').textContent)+
    '<p>Use 1× to follow. Changing the speed of the sim can stop following. WingMan never changes it.</p>'+
    (choices.length?'<p>Return to 1× at 5 NM from the slot.</p>'+choices.map(c=>pair(c.rate+'× · time to return to 1×',duration(c.until))).join(''):
    '<p>Stay at 1× for now. To use 2× or 4×, fly straight and level in the same direction, more than 10,000 ft above the ground. You need at least 10 NM to go for 2× or 30 NM for 4×.</p>')+
    '<p>Times are real minutes and seconds. They assume the other pilot stays at 1× and both planes keep flying straight.</p>');
};
function analysis(){
  const a=live?.analysis??{seconds:742,inSlot:512,interruptions:1,stops:0,maxHorizontalFt:1540,maxVerticalFt:370,orbitSeconds:44,routeSeconds:180,trend:[670,574,455,370,230,184,147,84,66,79,158,174,90,58,24,17,28,14]};
  const top=Math.max(200,...a.trend);
  const pts=a.trend.map((v,i)=>[i*320/Math.max(1,a.trend.length-1),86-v*82/top].join(',')).join(' ');
  return pair(live?'This session':'Example session',duration(a.seconds+a.orbitSeconds))+
    (a.seconds||a.orbitSeconds||a.trend.length?
      pair('In position',duration(a.inSlot)+(a.seconds?' · '+Math.round(100*a.inSlot/a.seconds)+'%':''))+
      '<p>You are in position when you are within 150 ft of the square and within 50 ft of the chosen height. Time spent circling does not count.</p>'+
      (a.trend.length>1?pair('Horizontal error · recent samples',fmt(a.trend.at(-1))+' ft')+
      '<svg class="graph" viewBox="0 0 320 90" role="img" aria-label="Recent horizontal error, scale 0 to '+top+' feet"><path d="M0 '+(86-150*82/top)+'h320" stroke="var(--live)" stroke-dasharray="4 5"/><polyline stroke="var(--blue)" stroke-width="2" points="'+pts+'"/></svg>':'')+
      pair('Peak horizontal / vertical',fmt(a.maxHorizontalFt)+' / '+fmt(a.maxVerticalFt)+' ft')+
      pair('Following route / orbiting',duration(a.routeSeconds)+' / '+duration(a.orbitSeconds))+
      pair('Interruptions / stops',a.interruptions+' / '+a.stops)+(a.lastStop?pair('Last change',safe(a.lastStop)):''):
    '<p>Follow a lead to see accuracy and interruptions.</p>')+
    '<p>Cleared on exit.</p>';
}
$('review').onclick=()=>{show('Flight analysis',analysis());$('dialog').dataset.review='1'};
$('dialog').onclose=()=>delete $('dialog').dataset.review;
function details(){
  const {s,p,g,blocked}=latest;
  if(s.rate!=null&&s.rate!==1)return $('simRate').click();
  const why=g?.reason||blocked;
  show('Flight details · '+s.name,
    pair('Guidance',safe($('phase').textContent))+'<p>'+safe($('why').textContent)+'</p>'+
    (live?.missing737Panel?'<p>WingMan cannot read the 737 panel. For PMDG, enable SDK data sharing and restart MSFS after the flight.</p>':'')+
    (why?'<p><b>'+safe(why)+'</b> · '+safe(explain[why]||'No reliable slot ETA right now.')+'</p>':
      latest.etaSettling?'<p>Waiting for steady measurements.</p>':'')+
    (s.speedIssue&&s.reportedGs!=null?pair('Lead · reported / calculated',fmt(s.reportedGs)+' / '+fmt(s.gs)+' kt'):'')+
    (g?pair('Ground speed · you / lead',fmt(g.gs)+' / '+(s.unknown?'—':fmt(s.gs))+' kt')+
      pair('True track · you / lead',heading(g.track)+' / '+(s.unknown?'—':heading(s.track)))+
      pair('Height correction',sign(g.dz)+' ft')+
      (s.orbit?pair('Orbit radius',s.radius.toFixed(2)+' NM'):
      (routeMode?pair('Recorded / requested',(live?.routeLength??p.behind).toFixed(2)+' / '+p.behind.toFixed(2)+' NM'):'')+
      (!s.unknown&&!s.routeBuilding&&!s.paused?pair('Horizontal time to slot',latest.horizontal)+pair('Height time',latest.vertical):'')+
      '<p>You can change height and distance at the same time. ETA shows the longer time. ~ means WingMan used the planned climb or descent rate. The time settles over 2 seconds and resets when you move the square.</p>'):'')+
    '<button class="choice" id="helpMore">Read flight help</button>');
  $('helpMore').onclick=$('help').onclick;
}
$('state').onclick=details;
$('times').onclick=$('etaDetail').onclick=()=>{if(!GroundView.open())details()};
$('trend').onclick=()=>{
  if(GroundView.open())return;
  const {trend}=latest;
  show('Range',pair('Guidance',safe($('phase').textContent))+
    '<p><b>'+safe($('trendRate').textContent)+'</b></p><p>'+safe(trend.tip)+'</p>'+
    '<p>Closing means the gap is shrinking. Opening means it is growing. The forecast does not control your aircraft.</p>');
};


// Native host. Only this branch subscribes to the WebView message channel.
const optionNumbers=['behind','height','side','minIas','maxIas','maxMach','maxVs','circleHeight','circleIas','samples','ceiling'];
const optionFlags=['alt','speed','heading','autoVs','autoResume','manual','assist','dev','holdLast','circleBelow','autoUpdate','observeOnly'];
const filters=['wingman','live','all'];
let previousList='',previousFollowers='',lastReview=0;
function saveOptions(){
  if(!live||optionNumbers.some(id=>!$(id).validity.valid||!Number.isFinite(number(id))))return;
  const options={route:routeMode,trackUp,autoSmooth:$('smoothing').value==='auto'};
  for(const id of optionNumbers)options[id]=number(id);
  for(const id of optionFlags)options[id]=yes(id);
  send('settings',options);
}
function nativeList(){
  const stamp=JSON.stringify([live.selectedKey,live.ownNose,mode,byName,document.documentElement.lang,live.rows]);
  if(previousList===stamp)return;
  previousList=stamp;
  const list=live.rows.slice().sort((a,b)=>Number(!!b.star)-Number(!!a.star)||
    (byName?a.name.localeCompare(b.name):(a.range??Infinity)-(b.range??Infinity)||
      Number(!!a.appOnly)-Number(!!b.appOnly)||(a.appOnly?a.name.localeCompare(b.name):0)));
  const existing=new Map(Array.from($('traffic').children,row=>[row.dataset.key,row]));
  text('count',list.length);
  for(const [index,s] of list.entries()){
    let row=existing.get(s.key);existing.delete(s.key);
    if(!row){
      row=document.createElement('button');row.className='target-row';row.dataset.key=s.key;
      row.innerHTML='<span class="symbol"></span><span><b></b><small></small></span><span><b></b><small></small></span>';
      row.onclick=()=>{if(mode==='idle')send('select',s.key)};
    }
    paintContact(row,s);
    GroundView.row(row,s);
    row.dataset.kind=s.wingMan?'wingman':'msfs';row.dataset.lost=!s.appOnly&&!s.canFollow;
    row.setAttribute('aria-pressed',s.key===live.selectedKey);row.setAttribute('aria-disabled',mode!=='idle');
    if($('traffic').children[index]!==row)$('traffic').insertBefore(row,$('traffic').children[index]??null);
  }
  for(const row of existing.values())row.remove();
}
// Only the instruction is a live region. Values can change four times per
// second and must not restart the pulse or trigger screen readers on each tick.
function guidanceSpeed(plan,mach){
  return mach?'M '+plan.mach.toFixed(3):fmt(plan.ias)+' kt';
}
function renderPilotGuide(packet){
  const readOnly=yes('observeOnly'), observing=packet.mode==='observing';
  const action=readOnly?null:packet.pilotAction;
  const mcp=readOnly?null:packet.mcp;
  const checks=$('mcpChecks');
  const items=mcp?.items||[];
  checks.hidden=!items.length;
  const checkStamp=JSON.stringify(items);
  if(checks.dataset.stamp!==checkStamp){
    checks.dataset.stamp=checkStamp;
    const previous=new Map(Array.from(checks.children,el=>[el.dataset.key,el]));
    items.forEach(({key,label,state},i)=>{
      let tag=previous.get(key);previous.delete(key);
      if(!tag){tag=document.createElement('span');tag.dataset.key=key}
      const prefix=state==='ok'?'✓ ':state==='auto'?'Auto · ':'! ';
      tag.dataset.state=state;
      if(tag.textContent!==prefix+label)tag.textContent=prefix+label;
      if(checks.children[i]!==tag)checks.insertBefore(tag,checks.children[i]||null);
    });
    for(const node of previous.values())node.remove();
  }
  const guide=$('pilotGuide'), values=$('guideValues');
  const plan=readOnly&&observing?packet.plan:null;
  const waiting=packet.mode==='waiting';
  const valid=!!plan&&[plan.magneticHeading,plan.ias,plan.mach,plan.altitudeFeet,plan.verticalSpeedFpm].every(Number.isFinite);
  const mach=!!packet.useMach;
  let label='You fly',message='';
  if(mcp){
    label='MCP';
    message=mcp.instruction||'';
  }else if(action){
    label=packet.mode==='idle'?'Follow stopped':'Pilot action';
    message=action;
  }else if(readOnly&&!valid){
    if(waiting||observing)message=packet.why||'Waiting for fresh lead data';
    else if(!packet.selectedKey)message='Pick a pilot, then click Preview flight.';
    else message=packet.canFollow?'Click Preview flight to see what to set.':packet.why||'Waiting for data';
  }
  guide.hidden=!readOnly&&!action&&!mcp;
  if(guide.hidden){label='';message=''}
  const stamp=JSON.stringify([label,message,!!action,!!mcp]);
  if(guide.dataset.notice!==stamp){
    guide.dataset.notice=stamp;
    guide.dataset.kind=mcp?'mcp':action?'action':'advice';
    text('guideLabel',label);text('guideAction',message);
  }
  values.hidden=!valid;
  const field=(id,enabled,value)=>{
    const el=$(id),out=el.querySelector('b');
    el.hidden=!valid||!enabled;
    const displayed=el.hidden?'':value;
    if(out.textContent!==displayed)out.textContent=displayed;
  };
  if(valid){
    const speedLabel=$('guideSpeed').querySelector('small'),unit=mach?'Mach':'IAS';
    if(speedLabel.textContent!==unit)speedLabel.textContent=unit;
  }
  field('guideSpeed',yes('speed'),valid?(mach?plan.mach.toFixed(3):guidanceSpeed(plan,false)):'');
  field('guideHeading',yes('heading'),valid?heading(plan.magneticHeading):'');
  field('guideAltitude',yes('alt'),valid?fmt(plan.altitudeFeet)+' ft':'');
  field('guideVs',yes('alt'),valid?sign(plan.verticalSpeedFpm)+' ft/min':'');
  // Keep the open details dialog in sync, including loss of telemetry.
  if($('suggestions')){
    const next=packet.plan;
    text('panelReadback',packet.ap||'—');
    text('leadAge',packet.age==null?'—':packet.age+' ms');
    $('suggestions').hidden=!next;
    text('suggestSpeed',next?guidanceSpeed(next,mach)+' / '+heading(next.magneticHeading):'');
    text('suggestHeight',next?fmt(next.altitudeFeet)+' ft / '+sign(next.verticalSpeedFpm)+' ft/min':'');
    text('suggestLimit',next?next.limit||'':'');
  }
}
function renderDesktop(s,g,p){
  const busy=mode!=='idle',wait=mode==='waiting',pending=mode==='pending';
  const warning=live.paused||live.simRate!=null&&live.simRate!==1;
  $('follow').disabled=!busy&&(!live.canFollow||!!document.querySelector('input:enabled:invalid'));
  $('follow').dataset.stop=busy;
  $('follow').innerHTML=icon(busy?'stop':'target')+(wait?'Cancel resume':pending?'Cancel':mode==='observing'?'Stop preview':busy?'Stop following':yes('observeOnly')?'Preview flight':'Follow user');
  $('follow').title=mode==='observing'?'Stop the preview. You keep flying.':busy?'Stop following. Keep the current cockpit settings.':yes('observeOnly')?'You fly. Follow the suggested values below.':live.why;
  const phase=warning?live.paused?'Simulation paused':'Manual · '+live.simRate+'×':
    live.mcp?.instruction?'Check MCP':
    live.holding?'Data hold · Commands paused':live.remembered?'Last known course':
    mode==='observing'?'Read only · '+s.name:wait?'Waiting for '+s.name:pending?live.missing737Panel?'No 737 MCP data':s.routeBuilding?'Recording route':'Preparing to follow':
    live.routeFallback?'Formation · '+s.name:
    busy?(s.orbit?'Circling ':routeMode?'Following route · ':'Following ')+s.name:live.canFollow?'Ready to follow':'Follow off';
  const why=live.brakeStatus||(live.routeFallback?'Recording route':null) || (live.missing737Panel&&!warning&&!live.pilotAction?'PMDG? Check data sharing.':live.why);
  text('phase',phase);text('why',why);$('state').title=phase+' · '+why;
  $('state').dataset.kind=warning||wait||live.holding||live.remembered||live.missing737Panel||live.mcp?.instruction?'warn':mode==='active'?'good':'';
  text('sampleReading',live.samples?sampleCount(live.samples)+' · '+live.span.toFixed(1)+' s':'');
  $('limits').innerHTML='IAS <b>'+p.min+'–'+p.max+' kt</b> '+safe(p.source)+icon('right');
  text('speedReading',p.source+' · '+p.max+' kt');
  text('circleReading',yes('circleBelow')?'Resume above '+fmt(number('circleHeight')+100)+' ft AGL':'');
  displayModes(live.master,live.vsMode);
  renderPilotGuide(live);
  $('connection').innerHTML='<i></i> MSFS'+(live.sim?'':' offline');
  $('connection').classList.toggle('offline',!live.sim);
  $('relay').classList.toggle('offline',!live.relay);
  $('relay').querySelector('span').textContent=!live.relay?'offline':live.rtt==null?'':live.rtt+' ms';
  $('pilot').toggleAttribute('data-verbatim',!!live.pilot);
  text('pilot',live.pilot||($('app').classList.contains('narrow')?'Name':'Pilot name'));
  $('pin').setAttribute('aria-pressed',live.pin);
  $('sharing').checked=live.share;$('private').hidden=live.share;$('followers').hidden=!live.share;
  const followers='<span>'+(live.followers.length?'Following you':'No followers')+'</span>'+
    live.followers.map(a=>'<b>'+safe(a.name)+' <em>'+(a.range==null?'—':a.range.toFixed(2)+' NM')+'</em></b>').join('');
  if(followers!==previousFollowers){previousFollowers=followers;$('followers').innerHTML=followers}
  $('unread').hidden=!live.unread;text('unread',Math.min(99,live.unread));
  text('version','v'+live.version);
  $('check').disabled=$('version').disabled=live.checking||live.installing;
  text('check',live.checking?'Checking…':'Check for updates');
  $('updateActions').hidden=!live.update&&!live.installing&&!live.updateLabel;
  const auto=live.remaining!=null;
  text('updateText',live.installing?'Updating…':live.update?'v'+live.update+' · '+(auto?'Update in':'Update available'):live.updateLabel);
  $('countdown').hidden=!auto;text('countdown',live.remaining+'s');
  $('install').hidden=$('skip').hidden=!live.update||live.installing;
  $('install').disabled=$('skip').disabled=live.checking;
  if($('dialog').open&&$('dialog').dataset.review&&performance.now()-lastReview>=1000){$('body').innerHTML=analysis();lastReview=performance.now()}
}
let lastPmdgPrompt,previousSpeedProfile;
function showPmdgSetup(prompt,reply=send){
  if(!prompt||prompt.id===lastPmdgPrompt||$('dialog').open)return;
  lastPmdgPrompt=prompt.id;
  const models=names=>'<b data-verbatim>'+names.map(safe).join('<br>')+'</b>';
  const restart='<p>Finish your flight, then restart MSFS to use the new setting.</p>';
  let html='';
  if(prompt.ask){
    html=models(prompt.models)+
      '<p>WingMan needs cockpit data to control the autopilot in your PMDG 737. Other apps on this PC will also be able to read it.</p>'+
      '<p>Allow WingMan to enable cockpit data sharing?</p>'+
      '<small data-verbatim>737_Options.ini · [SDK] EnableDataBroadcast=1</small>'+
      (prompt.running?restart:'')+
      '<div class="pair"><button id="pmdgLater">Not now</button><button class="primary" id="pmdgAllow">Enable sharing</button></div>';
  }else{
    if(prompt.models.length)html='<p>Cockpit data sharing enabled.</p>'+models(prompt.models)+
      (prompt.running?restart:'<p>The setting takes effect the next time you load the 737.</p>');
    if(prompt.failed.length)html+='<p>Could not confirm the change. Close MSFS and reopen WingMan to try again.</p>'+models(prompt.failed);
    html+='<button class="primary" id="pmdgDone">OK</button>';
  }
  show('PMDG 737 cockpit data',html);
  let allow=false;
  $('dialog').addEventListener('close',()=>reply('pmdgSetup',{id:prompt.id,allow}),{once:true});
  if(prompt.ask){
    $('pmdgLater').onclick=close;
    $('pmdgAllow').onclick=()=>{allow=true;close()};
  }else $('pmdgDone').onclick=close;
}
function syncDesktop(packet){
  if(!live){Languages.select(packet.language);Hints.set(packet.showTips!==false);restoreView(packet.view)}
  live=packet;mode=live.mode;
  refreshRecorder();
  const o=live.options;routeMode=o.route;trackUp=o.trackUp;
  $('devHelp').title=live.automaticParts?'Automatic sharing · '+live.partStatus:'Recording and sharing options';
  $('devHelp').classList.toggle('sharing',!!live.automaticParts);
  const changedProfile=previousSpeedProfile!==live.speedProfile;
  previousSpeedProfile=live.speedProfile;
  for(const id of optionNumbers)if((document.activeElement!==$(id)||changedProfile&&['minIas','maxIas','maxMach','maxVs','ceiling'].includes(id))&&number(id)!==o[id])$(id).value=o[id];
  for(const id of optionFlags)$(id).checked=o[id];
  $('smoothing').value=o.autoSmooth?'auto':'manual';
  $('theme').value=live.theme;appearance();
  for(const b of document.querySelectorAll('.filter'))b.setAttribute('aria-pressed',filters[live.filters]===b.dataset.filter);
  nativeList();render();document.body.classList.add('ready');
  GroundView.render();
  if(mode==='idle')showPmdgSetup(live.pmdgSetup);
}
function startDesktop(){
  $('theme').onchange=()=>{appearance();send('theme',$('theme').value)};
  $('minimize').onclick=()=>send('minimize');
  $('closeWindow').onclick=()=>send('closeWindow');
  $('pin').title='Keep on top';$('pin').onclick=()=>send('pin',!live.pin);
  $('follow').onclick=()=>send(mode==='idle'?yes('observeOnly')?'observe':'follow':'stop',live.selectedKey);
  $('sharing').onchange=()=>send('share',yes('sharing'));
  $('orientation').onclick=()=>{trackUp=!trackUp;render();saveOptions()};
  $('autoResume').onchange=$('autoUpdate').onchange=null;
  for(const id of [...optionFlags,...optionNumbers,'smoothing']){
    const el=$(id);
    el.addEventListener('change',()=>{render();saveOptions()});
    if(el.type==='range'){
      el.addEventListener('input',saveOptions);
      el.addEventListener('pointerup',saveOptions);
      el.addEventListener('keydown',e=>{if(e.key==='0')saveOptions()});
    }
  }
  document.onkeydown=e=>{
    if(e.key==='Escape'&&mode!=='idle'&&!$('dialog').open){e.preventDefault();send('stop')}
  };
  $('sort').onclick=()=>{byName=!byName;text('sort',byName?'Name ↑':'Range ↑');nativeList()};
  for(const b of document.querySelectorAll('.filter'))b.onclick=()=>send('filter',filters.indexOf(b.dataset.filter));
  for(const id of ['scan','install','skip','check'])$(id).onclick=()=>send(id);
  $('version').onclick=$('check').onclick;$('locateRuntime').onclick=()=>send('runtime');
  const edit=$('identity').onclick;
  $('identity').onclick=()=>{edit();$('name').value=live.pilot;$('name').select();
    $('saveName').onclick=()=>{const name=$('name').value.trim();if(name&&name!==live.pilot)send('name',name);close()}};
  $('messages').onclick=()=>{send('read');show('Messages',live.messages.map(m=>'<p>'+safe(m)+'</p>').join('')||'<p>No messages this session.</p>')};
  $('ap').onclick=$('connection').onclick=()=>{show('Aircraft & connection',
    pair('Simulator',live.sim?'Connected':'Offline')+pair('Adapter',safe(live.profile))+
    pair('Pilot assistance',yes('assist')?'On request':'Off')+pair('AP master','<span id="apModeDetail">'+modeState(live.master)+'</span>')+
    pair('Vertical speed mode','<span id="vsModeDetail">'+modeState(live.vsMode)+'</span>')+
    '<p>Green means on. Red means off. A dash means no current data. These indicators do not change the controls.</p>'+
    '<p id="panelReadback"></p><div id="suggestions"'+(live.plan?'':' hidden')+'>'+
      pair('Suggested speed / heading','<span id="suggestSpeed"></span>')+
      pair('Suggested altitude / V/S','<span id="suggestHeight"></span>')+
      '<p id="suggestLimit"></p></div>'+pair('Relay',safe($('relay').querySelector('span').textContent||'—'))+
    pair('Lead sample age','<span id="leadAge"></span>')+
    (yes('observeOnly')?'<p><b>Read only.</b> These are suggestions. You decide what to set in the cockpit.</p>':
    '<p>When following starts, WingMan can turn on the autopilot, arm the autothrottle and select vertical speed. Check all three. You may still need to select speed mode.</p>'));
    renderPilotGuide(live);
  };
  $('diagnostics').onclick=GroundView.showChecks;
  $('redline').onclick=()=>show('Airspeed limits',pair('Active limit',safe(live.source)+' · '+fmt(live.cap)+' kt')+
    '<p>With Manual maximum off, IAS and Mach show the limits from MSFS. As you climb, the Mach limit can lower the maximum IAS. A dash means no reading.</p>'+
    '<p>WingMan stays 3 kt below the IAS limit and 0.01 below the Mach limit. The lower speed applies. The heading above shows the active limit.</p>'+
    '<p>Turn on Manual maximum to set both limits separately. WingMan remembers them for this aircraft type. If MSFS provides neither limit, these values are the fallback.</p>');
  $('samplesInfo').onclick=()=>show('Position smoothing',pair('Position history',sampleCount(live.samples)+' · '+live.span.toFixed(1)+' s')+
    pair('Speed from positions',live.speedCheck==null?'—':fmt(live.speedCheck)+' kt')+
    '<p>WingMan uses fewer positions up close to react faster. Farther away, it uses more to smooth out small jumps.</p><p>At 10 updates per second it uses 3 positions up to 0.5 NM, 5 up to 2 NM, 8 up to 10 NM and 12 beyond. It uses fewer in turns or with slower updates.</p>');
  WindowView.connect(size=>send('size',size));
  window.chrome.webview.addEventListener('message',e=>{
    syncDesktop(e.data);
    WindowView.refresh(e.data.workHeight);
  });
  system.addEventListener('change',()=>send('systemDark',system.matches));
  send('ready',system.matches);
}
WindowView.init();
Hints.init(isNative?value=>send('showTips',value):null);
Languages.init(isNative?code=>send('language',code):null);
if(isNative)startDesktop();
else{
  scenario();if(location.hash==='#update')previewUpdate();
  const hidePreview=hidden=>{$('app').hidden=hidden;$('restorePreview').hidden=!hidden};
  $('minimize').onclick=$('closeWindow').onclick=()=>hidePreview(true);
  $('restorePreview').onclick=()=>hidePreview(false);
  $('reset').addEventListener('click',()=>hidePreview(false));
}
