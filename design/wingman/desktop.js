'use strict';
const etaClock=new Formation.EtaClock();
const send=(action,value=null)=>window.chrome.webview.postMessage({action,value});
const safe=value=>{const el=document.createElement('span');el.textContent=value??'—';return el.innerHTML};
const explain={
  'Path misses slot':'Your current path would pass beside the requested position. WingMan recalculates the ETA after the turn.',
  'Gap not closing':'You are gaining less than 2 ft/s toward the selected position. Check your selected speed and the lead’s ground speed.',
  'Leaving slot':'You are moving away from the requested position. You can still be closing on the lead itself. Check speed and heading.',
  'Height not closing':'The vertical gap is not shrinking. Check the altitude selector, vertical mode and climb limits.',
  'Lead turning':'The lead is turning. A straight-line prediction would be misleading.',
  'Recording route':'WingMan is collecting the actual track. Guidance waits until the recorded path covers the requested spacing.',
  'Waiting for track':'The lead has no reliable ground track or speed yet.',
  'Climb paused':'The climb is limited while airspeed recovers.',
  'Altitude limit':'The requested altitude exceeds the configured or aircraft limit.',
  'Passing through':'You are passing the position with different velocities.',
  'Ahead hold':'The lead is behind you. Check the current guidance status before changing course.'
};
function canProject(s){
  return !s.unknown&&!s.paused&&!s.speedIssue&&!s.routeBuilding&&!s.ahead&&!s.unavailable&&!s.lost&&
    (!s.rate||s.rate===1)&&Math.hypot(s.vf,s.vr)<750*kt;
}
function extras(s,g,p){
  const row=live?live.rows.find(r=>r.key===live.selectedKey):{star:s.src===wing?!!fleet[picked].star:null};
  $('favorite').hidden=row?.star==null;
  $('favorite').setAttribute('aria-pressed',!!row?.star);
  text('favorite',row?.star?'★':'☆');
  $('favorite').title=row?.star?'Remove from favourites':'Add to favourites';
  text('slotLabel',s.orbit?'Orbit':routeMode?'Route':'Slot');
  $('observeOnly').disabled=mode!=='idle';
  $('assist').disabled=mode!=='idle'||yes('observeOnly');
  $('assist').title='On explicit follow, request supported AP, autothrottle arm and V/S modes once. Check active modes in the cockpit.';
  $('holdLast').disabled=yes('autoResume')||routeMode;
  if($('holdLast').disabled)$('holdLast').checked=false;
  const rate=live?live.simRate:s.rate??1;
  text('simRate',rate==null?'—':rate+'×');
  $('simRate').classList.toggle('warn',rate!=null&&rate!==1);
  $('times').title=(explain[g?.reason]||'How is the arrival time calculated?')+' Click for details.';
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
    text('pathInfo',(routeMode?'Follow the lead’s recorded ground track through bends. Behind is distance along that track. Height stays relative to the live lead. Recording starts with Follow user.':'Aim for a position relative to the lead’s current direction.')+
      (mode!=='idle'?' Stop following to change mode.':''));
  }
  updatePath();
};
function refreshRecorder(){
  if(!live||!$('recordedAircraft'))return;
  const enabled=live.options.dev;
  text('recordedAircraft',enabled?live.aircraft:'Dev mode off');
  text('panelData',enabled?(live.panelFresh?'Receiving':'Waiting for panel'):'—');
  text('reportSize',live.reports+' / '+live.events);
  text('reportUpload',live.mayReport?'Available on exit':'Unavailable');
  $('saveReport').disabled=!enabled||!live.reports;
}
$('devHelp').onclick=()=>{
  show('Dev mode · Private by default',
  (live?pair('Aircraft','<span id="recordedAircraft"></span>')+pair('Panel data','<span id="panelData"></span>')+
    pair('Samples / events','<span id="reportSize"></span>')+pair('Upload','<span id="reportUpload"></span>')+
    '<button id="saveReport" type="button">Save a local copy</button>':'<p>This preview never records or sends data.</p>')+
  '<p>Fly normally. Each pilot records their own cockpit. No target or Follow user required. Receiving means data is arriving, not that control has been verified.</p>'+
  '<p>Up to two hours in memory. Flight samples once a second, plus panel changes as received. Busy sessions can drop older events. Turning Dev mode off or updating clears the recording.</p>'+
  '<p>Includes WingMan version, aircraft family, speeds, altitude, heading, configuration, throttle, mode flags, selector and switch changes, relative errors, commanded values, readback, timing and numeric errors.</p>'+
  '<p>No coordinates, names, pilot IDs, flight path or message files are included. The receiving server can see your network address.</p>'+
  '<p>On normal exit choose Send report, Save locally or Discard. Upload requires a connected relay and your consent. ZIP or JSON. Server cleanup removes reports after 14 days. Local copies stay with you.</p>');
  if(live){refreshRecorder();$('saveReport').onclick=()=>send('saveReport')}
};
$('help').onclick=()=>show('Flight help',
  '<p><b>Is WingMan following?</b> Check the status beside the blue or red button. An empty ETA only means there is no reliable arrival time. Click the ETA to see why.</p>'+
  '<p><b>Path misses slot</b> (Off course) · '+explain['Path misses slot']+'</p><p><b>Gap not closing</b> (No closure) · '+explain['Gap not closing']+'</p>'+
  '<p>Blue marks the lead. Yellow is you. The dashed square is your requested position. A small open circle shows where you may be in 10 real seconds, relative to the lead.</p>'+
  '<p>Formation lets you switch to the recorded route. Use the sliders or arrow keys for the offsets. Press 0 on a slider to centre it.</p>'+
  '<p>Escape stops guidance while the main window has focus. It leaves the cockpit selectors and modes as they are. Check AP, A/T and V/S in the cockpit.</p>');
$('simRate').onclick=()=>{
  const {s,g,p}=latest;
  const choices=Formation.catchUp(s,g,p,live?live.ownAgl:14000);
  show('Simulation rate · Real time',pair('Current rate',$('simRate').textContent)+
    '<p>Guidance requires 1×. Changing the rate can stop following. WingMan never changes the simulator clock.</p>'+
    (choices.length?'<p>Manual catch-up estimates to 5 NM short of your slot. Return to 1× before joining.</p>'+choices.map(c=>pair(c.rate+'× · time to return to 1×',duration(c.until))).join(''):
    '<p>No accelerated segment suggested. This needs steady, aligned, level flight above 10,000 ft AGL, at least 10 NM to the slot for 2× and 30 NM for 4×.</p>')+
    '<p>Times use real seconds and assume the lead stays at 1×. A turn, rate change or drift invalidates the estimate.</p>');
};
function analysis(){
  const a=live?.analysis??{seconds:742,inSlot:512,interruptions:1,stops:0,maxHorizontalFt:1540,maxVerticalFt:370,orbitSeconds:44,routeSeconds:180,trend:[670,574,455,370,230,184,147,84,66,79,158,174,90,58,24,17,28,14]};
  const top=Math.max(200,...a.trend);
  const pts=a.trend.map((v,i)=>[i*320/Math.max(1,a.trend.length-1),86-v*82/top].join(',')).join(' ');
  return pair(live?'This session':'Example session',duration(a.seconds+a.orbitSeconds))+
    (a.seconds||a.orbitSeconds||a.trend.length?
      pair('In position',duration(a.inSlot)+(a.seconds?' · '+Math.round(100*a.inSlot/a.seconds)+'%':''))+
      '<p>Within 150 ft horizontally and 50 ft vertically of your selected position, excluding orbits.</p>'+
      (a.trend.length>1?pair('Horizontal error · recent samples',fmt(a.trend.at(-1))+' ft')+
      '<svg class="graph" viewBox="0 0 320 90" role="img" aria-label="Recent horizontal error, scale 0 to '+top+' feet"><path d="M0 '+(86-150*82/top)+'h320" stroke="var(--live)" stroke-dasharray="4 5"/><polyline stroke="var(--blue)" stroke-width="2" points="'+pts+'"/></svg>':'')+
      pair('Peak horizontal / vertical',fmt(a.maxHorizontalFt)+' / '+fmt(a.maxVerticalFt)+' ft')+
      pair('Following route / orbiting',duration(a.routeSeconds)+' / '+duration(a.orbitSeconds))+
      pair('Interruptions / stops',a.interruptions+' / '+a.stops)+(a.lastStop?pair('Last change',safe(a.lastStop)):''):
    '<p>Start following to see time in position, errors and interruptions here.</p>')+
    '<p>Session only. Closing WingMan clears this analysis.</p>';
}
$('review').onclick=()=>{show('Flight analysis',analysis());$('dialog').dataset.review='1'};
$('dialog').onclose=()=>delete $('dialog').dataset.review;
function details(){
  const {s,p,g,blocked}=latest;
  if(s.rate!=null&&s.rate!==1)return $('simRate').click();
  const why=g?.reason||blocked;
  show('Flight details · '+s.name,
    pair('Guidance',safe($('phase').textContent))+'<p>'+safe($('why').textContent)+'</p>'+
    (why?'<p><b>'+safe(why)+'</b> · '+safe(explain[why]||'No reliable slot ETA right now.')+'</p>':'')+
    (g?pair('Ground speed · you / lead',fmt(g.gs)+' / '+(s.unknown?'—':fmt(s.gs))+' kt')+
      pair('True track · you / lead',heading(g.track)+' / '+(s.unknown?'—':heading(s.track)))+
      pair('Height correction',sign(g.dz)+' ft')+
      (s.orbit?pair('Orbit radius',s.radius.toFixed(2)+' NM'):
      (routeMode?pair('Recorded / requested',(live?.routeLength??p.behind).toFixed(2)+' / '+p.behind.toFixed(2)+' NM'):'')+
      (!s.unknown&&!s.routeBuilding&&!s.paused?pair('Horizontal time to slot',duration(g.horizontal))+pair('Height time',(g.planned?'~':'')+duration(g.vertical)):'')+
      '<p>ETA uses the longer of both times. ~ marks a planned vertical rate. Times settle over two seconds and reset immediately when the requested position changes. The ETA assumes steady motion.</p>'):'')+
    '<button class="choice" id="helpMore">Read flight help</button>');
  $('helpMore').onclick=$('help').onclick;
}
$('state').onclick=$('times').onclick=$('etaDetail').onclick=details;
document.addEventListener('keydown',e=>{if(e.key==='F1'){e.preventDefault();$('help').click()}});


// Native host. Only this branch subscribes to the WebView message channel.
const optionNumbers=['behind','height','side','minIas','maxIas','maxMach','maxVs','circleHeight','circleIas','samples','ceiling'];
const optionFlags=['alt','speed','heading','autoVs','autoResume','manual','assist','dev','holdLast','circleBelow','autoUpdate','observeOnly'];
const filters=['wingman','live','all'];
let previousList='',lastSize='',lastReview=0;
function saveOptions(){
  if(!live||optionNumbers.some(id=>!$(id).validity.valid||!Number.isFinite(number(id))))return;
  const options={route:routeMode,trackUp,autoSmooth:$('smoothing').value==='auto'};
  for(const id of optionNumbers)options[id]=number(id);
  for(const id of optionFlags)options[id]=yes(id);
  send('settings',options);
}
function nativeList(){
  const stamp=JSON.stringify([live.selectedKey,mode,byName,live.rows]);
  if(previousList===stamp)return;
  previousList=stamp;
  const list=live.rows.slice().sort((a,b)=>Number(!!b.star)-Number(!!a.star)||(byName?a.name.localeCompare(b.name):(a.range??Infinity)-(b.range??Infinity)));
  const existing=new Map(Array.from($('traffic').children,row=>[row.dataset.key,row]));
  text('count',list.length);
  for(const [index,s] of list.entries()){
    let row=existing.get(s.key);existing.delete(s.key);
    if(!row){
      row=document.createElement('button');row.className='target-row';row.dataset.key=s.key;
      row.innerHTML='<span class="symbol">'+icon('jet')+'</span><span><b></b><small></small></span><span><b></b><small></small></span>';
      row.onclick=()=>{if(mode==='idle')send('select',s.key)};
    }
    const names=row.querySelectorAll('b'),labels=row.querySelectorAll('small');
    names[0].textContent=(s.star?'★ ':'')+s.name;labels[0].textContent=s.model;
    names[1].textContent=s.distance;labels[1].textContent=s.status;
    row.querySelector('svg').style.transform='rotate('+(Number(s.track)||0)+'deg)';
    row.title=s.name+' · '+s.model+' · '+s.status;
    row.dataset.kind=s.wingMan?'wingman':'msfs';row.dataset.lost=!s.canFollow;
    row.setAttribute('aria-pressed',s.key===live.selectedKey);row.setAttribute('aria-disabled',mode!=='idle');
    if($('traffic').children[index]!==row)$('traffic').insertBefore(row,$('traffic').children[index]??null);
  }
  for(const row of existing.values())row.remove();
}
function renderDesktop(s,g,p){
  const busy=mode!=='idle',wait=mode==='waiting',pending=mode==='pending';
  const warning=live.paused||live.simRate!=null&&live.simRate!==1;
  $('follow').disabled=!busy&&(!live.canFollow||!!document.querySelector('input:enabled:invalid'));
  $('follow').dataset.stop=busy;
  $('follow').innerHTML=icon(busy?'stop':'target')+(wait?'Cancel resume':pending?'Cancel':mode==='observing'?'Stop preview':busy?'Stop following':yes('observeOnly')?'Preview flight':'Follow user');
  $('follow').title=busy?'Stop further commands. Leave selectors unchanged.':live.why;
  const phase=warning?live.paused?'Simulation paused':'Manual · '+live.simRate+'×':
    live.holding?'Data hold · Commands paused':live.remembered?'Last known course':
    mode==='observing'?'Read only · '+s.name:wait?'Waiting for '+s.name:pending?s.routeBuilding?'Recording route':'Preparing to follow':
    busy?(s.orbit?'Circling ':routeMode?'Following route · ':'Following ')+s.name:live.canFollow?'Ready to follow':'Follow off';
  text('phase',phase);text('why',live.why);$('state').title=phase+' · '+live.why;
  $('state').dataset.kind=warning||wait||live.holding||live.remembered?'warn':mode==='active'?'good':'';
  text('samplesInfo',live.samples?live.samples+' samples · '+live.span.toFixed(1)+' s':'How smoothing works');
  $('limits').innerHTML='IAS <b>'+p.min+'–'+p.max+' kt</b> '+safe(p.source)+icon('right');
  text('redline',p.source+' limit · '+p.max+' kt');
  text('circleRule',yes('circleBelow')?'Resume above '+fmt(number('circleHeight')+100)+' ft AGL':'How circling works');
  text('ap',live.master==null?'AP —':!live.master?'AP off':live.vsMode?'AP · V/S':'AP on');
  $('ap').title=live.ap;
  $('connection').innerHTML='<i></i> MSFS'+(live.sim?'':' offline');
  $('connection').classList.toggle('offline',!live.sim);
  $('relay').classList.toggle('offline',!live.relay);
  $('relay').querySelector('span').textContent=!live.relay?'offline':live.rtt==null?'':live.rtt+' ms';
  text('pilot',live.pilot||'Pilot name');$('pin').setAttribute('aria-pressed',live.pin);
  $('sharing').checked=live.share;$('private').hidden=live.share;$('followers').hidden=!live.share;
  $('followers').innerHTML='<span>'+(live.followers.length?'Following you':'No followers')+'</span>'+
    live.followers.map(a=>'<b>'+safe(a.name)+' <em>'+(a.range==null?'—':a.range.toFixed(2)+' NM')+'</em></b>').join('');
  $('unread').hidden=!live.unread;text('unread',Math.min(99,live.unread));
  text('version',live.checking?'Checking…':'v'+live.version);
  $('check').disabled=$('version').disabled=live.checking||live.installing;
  text('check',live.checking?'Checking…':'Check for updates');
  $('updateActions').hidden=!live.update&&!live.installing&&!live.updateLabel;
  const auto=live.remaining!=null;
  text('updateText',live.installing?'Updating…':live.update?auto?'Update in':'Update available':live.updateLabel);
  $('countdown').hidden=!auto;text('countdown',live.remaining+'s');
  $('install').hidden=$('skip').hidden=!live.update||live.installing;
  $('install').disabled=$('skip').disabled=live.checking;
  if($('dialog').open&&$('dialog').dataset.review&&performance.now()-lastReview>=1000){$('body').innerHTML=analysis();lastReview=performance.now()}
}
function syncDesktop(packet){
  live=packet;mode=live.mode;
  refreshRecorder();
  const o=live.options;routeMode=o.route;trackUp=o.trackUp;
  for(const id of optionNumbers)if(document.activeElement!==$(id)&&number(id)!==o[id])$(id).value=o[id];
  for(const id of optionFlags)$(id).checked=o[id];
  $('smoothing').value=o.autoSmooth?'auto':'manual';
  $('theme').value=live.theme;appearance();
  for(const b of document.querySelectorAll('.filter'))b.setAttribute('aria-pressed',filters[live.filters]===b.dataset.filter);
  nativeList();render();document.body.classList.add('ready');
}
function startDesktop(){
  $('theme').onchange=()=>{appearance();send('theme',$('theme').value)};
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
  $('ap').onclick=$('connection').onclick=()=>show('Aircraft & connection',
    pair('Simulator',live.sim?'Connected':'Offline')+pair('Adapter',safe(live.profile))+
    pair('Pilot assistance',yes('assist')?'On request':'Off')+pair('AP master',safe($('ap').textContent))+
    '<p>'+safe(live.ap)+'</p>'+(live.plan?pair('Proposed IAS / HDG',fmt(live.plan.ias)+' kt / '+heading(live.plan.magneticHeading))+
      pair('Proposed ALT / V/S',fmt(live.plan.altitudeFeet)+' ft / '+sign(live.plan.verticalSpeedFpm)+' ft/min')+
      '<p>'+safe(live.plan.limit)+'</p>':'')+pair('Relay',safe($('relay').textContent))+
    pair('Lead sample age',live.age==null?'—':live.age+' ms')+
    '<p>Auto AP / A/T / V/S only requests supported modes when you start following. An armed autothrottle may still need a speed mode. Confirm each mode in the cockpit.</p>');
  $('diagnostics').onclick=()=>show('Traffic diagnostics',pair('Visible aircraft',live.rows.length)+
    pair('Relay',safe($('relay').textContent))+pair('Active history',live.samples+' samples')+pair('Recorded track',live.routeLength.toFixed(2)+' NM')+
    '<p>Scanning is automatic when MSFS contacts are enabled. A name without a position cannot be followed.</p>');
  $('redline').onclick=()=>show('Airspeed limits',pair('Active limit',safe(live.source)+' · '+fmt(live.cap)+' kt')+
    '<p>MSFS supplies the upper limit where available. With manual maximum enabled, the lower of the IAS and pressure-corrected Mach caps wins. Changing either leaves the other intact. Minimum IAS is set separately.</p>');
  $('samplesInfo').onclick=()=>show('Position smoothing',pair('Position history',live.samples+' samples · '+live.span.toFixed(1)+' s')+
    pair('Speed from positions',live.speedCheck==null?'—':fmt(live.speedCheck)+' kt')+
    '<p>At 10 Hz Auto uses 3 samples to 0.5 NM, 5 to 2 NM, 8 to 10 NM and 12 beyond. A turn shortens the history. Lower update rates use fewer samples where possible.</p>');
  new ResizeObserver(()=>{
    const size={compact:$('app').classList.contains('compact'),height:$('app').offsetHeight};
    const stamp=JSON.stringify(size);
    if(live&&stamp!==lastSize){lastSize=stamp;send('size',size)}
  }).observe($('app'));
  window.chrome.webview.addEventListener('message',e=>syncDesktop(e.data));
  send('ready');
}
if(isNative)startDesktop();
else{scenario();if(location.hash==='#update')previewUpdate()}
