// Native packets and offline fixtures share the same instruments.
'use strict';
const isNative=document.body.classList.contains('native');
let live=null,routeMode=false;
const $=id=>document.getElementById(id);
for(const control of [document.querySelector('label[for="smoothing"]'),$('smoothing'),$('samples'),$('samplesInfo')])
  control.title=$('smoothingTip').textContent;
const {nm,rad,kt,clamp,step,offset,duration,sampleWindow,geometry,orbitRadius,cas}=Formation;
const number=id=>$(id).valueAsNumber, yes=id=>$(id).checked, fmt=n=>Math.round(n).toLocaleString('en-US');
const text=(id,value)=>$(id).textContent=value;
const sign=n=>(n<0?'−':n>0?'+':'')+fmt(Math.abs(n));
const icon=name=>'<svg><use href="#i-'+name+'"/></svg>';
const heading=a=>String(Math.round((a+360)%360)%360).padStart(3,'0')+'°';
const range=ft=>(ft/nm).toFixed(2)+' NM';
const wing='WingMan',local='MSFS';
const fleet = [
  {name:'Albatross',type:'Boeing 787-10',src:wing,track:32,f:-.32*nm,r:-.06*nm,z:-120,vf:30,vr:8,gs:285,vs:650,leadVs:350,agl:8300},
  {name:'Orion',type:'Airbus A330',src:wing,track:41,f:-1.28*nm,r:.28*nm,z:300,vf:27,vr:-5,gs:276,vs:650,leadVs:950,agl:7880},
  {name:'ID S421',type:'Airbus A321',src:local,track:208,f:1.75*nm,r:-1.49*nm,z:1400,vf:25,vr:-8,gs:230,vs:650,leadVs:650},
  {name:'Falcon',type:'Boeing 737-800',src:wing,track:20,f:-4.7*nm,r:-1.1*nm,z:-620,vf:54,vr:14,gs:266,vs:650,leadVs:420,agl:8800},
  {name:'Horizon',type:'Airbus A350',src:wing,track:26,f:-12.6*nm,r:.76*nm,z:-2100,vf:19,vr:-1,gs:291,vs:650,leadVs:100,agl:10280},
  {name:'Coastal',type:'Airbus A320',src:local,label:true},
  {name:'Mistral',type:'',src:wing,label:true,appOnly:true}
];
const scenes={
  rate:{f:-18*nm,r:0,vf:315*kt,vr:0,rate:2,ownGs:300,agl:14500,vs:0,z:0,leadVs:0},
  route:{f:-1.35*nm,r:-.65*nm,z:-50,vf:15,vr:8,routeSlot:[-.82*nm,-.44*nm],
    path:[[0,0],[-.3*nm,0],[-.48*nm,-.04*nm],[-.67*nm,-.18*nm],[-.82*nm,-.44*nm]]},
  cockpit:{manualHeading:true},ng3:{manualVs:true,type:'Airbus A321',z:-1650,vs:0},join:{},stable:{f:-.1*nm,r:0,z:0,vf:0.6,vr:-.2,vs:350},
  ahead:{f:.21*nm,r:560,z:40,vf:-8,vr:-1,ahead:true},
  open:{f:-3.2*nm,r:-360,vf:-24,vr:0,gs:411,atCap:true},
  lost:{lost:true},climb:{climbCap:0,vs:0,z:-700},
  orbit:{agl:700,gs:85,f:-2.34*nm,r:.4*nm,leadVs:-200,vf:17,vr:285,z:300,vs:0},
  turn:{turning:true,f:-4.2*nm,r:1.3*nm,vr:-24,track:68},ground:{ground:true},
  timing:{irregular:true},conflict:{conflict:true}
};
let picked=0,mode='idle',filter='all',byName=false,trackUp=false,band,latest,updateTimer,unread=0;
const messages=[];
const system=matchMedia('(prefers-color-scheme: dark)');
function appearance(){
  const choice=$('theme').value;
  document.documentElement.dataset.tone=choice==='system' ? system.matches?'dark':'light' : choice;
}
try { $('theme').value=localStorage.getItem('WingMan.preview.theme') || 'system' } catch {}
$('theme').onchange=()=>{
  appearance();
  try {localStorage.setItem('WingMan.preview.theme',$('theme').value)} catch {}
};
system.onchange=appearance;
appearance();
function data(i=picked) {
  if(isNative)return {...live.target};
  const scenario=i===0 ? scenes[$('scene').value] : {};
  return {...fleet[i],...scenario,ground:$('scene').value==='ground'};
}
function prefs() {
  const height=offset(number('height')),right=offset(number('side'));
  const behind=clamp(number('behind') || 0,0,100);
  const machIas=cas(number('maxMach'),73600);
  const max=live?Math.floor(live.cap):yes('manual') ? Math.floor(Math.min(number('maxIas'),machIas)) : 317;
  const source=live?live.source:!yes('manual')?'MSFS':number('maxIas')<=machIas?'IAS':'Mach';
  return {height,right,behind,autoVs:yes('autoVs'),altitude:yes('alt'),maxVs:number('maxVs')||1500,
    max,min:number('minIas'),source};
}
function modeState(value){return value===true?'On':value===false?'Off':'—'}
function displayModes(ap,vs){
  for(const [id,value] of [['apMode',ap],['vsMode',vs]]){
    const tag=modeState(value), state=tag==='—'?'unknown':tag.toLowerCase();
    const el=$(id);
    if(el.dataset.state!==state){
      el.dataset.state=state;
      el.querySelector('b').textContent=tag;
    }
    const detail=$(id+'Detail');
    if(detail&&detail.dataset.state!==state){detail.dataset.state=state;detail.textContent=tag}
  }
}
function writeLog(line) {
  const clock=new Date().toLocaleTimeString('en-GB');
  if(messages.at(0)?.line===line) return;
  messages.unshift({clock,line});
  messages.length=Math.min(150,messages.length);
  $('unread').hidden=false;text('unread',Math.min(++unread,99));
}
function paintContact(row,s){
  const symbol=s.appOnly?'user':'jet';
  if(row.dataset.symbol!==symbol){
    row.querySelector('.symbol').innerHTML=icon(symbol);
    row.dataset.symbol=symbol;
  }
  // The list shows nose-to-nose direction, independently of map orientation.
  const relative=(s.nose??s.track??0)-(live?.ownNose??0);
  row.querySelector('svg').style.transform='rotate('+(s.appOnly?0:((relative+540)%360-180))+'deg)';
  const names=row.querySelectorAll('b'),labels=row.querySelectorAll('small');
  const label=(s.star?'★ ':'')+s.name;
  labels[0].textContent=s.model;
  const older=!!(s.wingMan&&s.olderVersion);
  names[0].classList.toggle('olderClient',older);
  if(older){
    // Keep the hovered element across position updates so its tooltip can open.
    const name=names[0].querySelector('span')||document.createElement('span');
    const warning=names[0].querySelector('i')||document.createElement('i');
    if(name.textContent!==label)name.textContent=label;
    const hint=Languages.translate('This pilot has not updated yet and is using an older version of WingMan.')+' (v'+s.olderVersion+')';
    if(warning.getAttribute('aria-label')!==hint){
      warning.setAttribute('role','img');warning.setAttribute('aria-label',hint);
      warning.title=hint;
    }
    if(!warning.parentNode){
      warning.innerHTML='<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M7.1 2.2a1 1 0 0 1 1.8 0l6.1 11a1 1 0 0 1-.9 1.5H1.9a1 1 0 0 1-.9-1.5z" fill="currentColor"/><path d="M8 6v3.4M8 12v.1" stroke="var(--panel)" stroke-width="1.7" stroke-linecap="round"/></svg>';
      names[0].replaceChildren(name,warning);
    }
  }else names[0].textContent=label;
  names[1].textContent=s.distance;labels[1].textContent=s.status;
  row.title=s.appOnly?s.name+' · Connected to WingMan. No live position available.':
    [s.name,s.model,s.status].filter(Boolean).join(' · ');
}
function drawList(){
  const list=fleet.map((_,i)=>({...data(i),i})).filter(s=>s.src===wing || filter==='all'||filter==='live'&&!s.label);
  list.sort((a,b)=>byName ? a.name.localeCompare(b.name) : (Math.hypot(a.f,a.r)||Infinity)-(Math.hypot(b.f,b.r)||Infinity));
  text('count',list.length);
  const selected=document.activeElement?.dataset?.index;
  $('traffic').replaceChildren(...list.map(s=>{
    const row=document.createElement('button');
    row.className='target-row'; row.dataset.index=s.i;row.dataset.kind=s.src===wing?'wingman':'msfs';
    row.dataset.lost=!!s.lost; row.setAttribute('aria-pressed',picked===s.i);
    const locked=mode!=='idle'&&s.i!==picked;
    row.setAttribute('aria-disabled',locked);
    const distance=s.appOnly?'':s.lost||s.label?'—':range(Math.hypot(s.f,s.r));
    const status=s.appOnly?'WingMan · In app':s.lost?'Signal lost':s.label?'Name only':s.src+' · Live';
    row.innerHTML='<span class="symbol"></span><span><b></b><small></small></span><span><b></b><small></small></span>';
    paintContact(row,{...s,model:s.type,distance,status});
    if(locked)row.title='Stop following before changing lead';
    else if(s.label&&!s.appOnly)row.title='Name without a position';
    row.onclick=()=>{
      if(locked){show('Lead locked','<p>Stop following '+data().name+' before switching leads.</p>');return}
      if(s.i!==picked) band=undefined;
      picked=s.i;drawList();render();
    };
    return row;
  }));
  if(selected!==undefined) $('traffic').querySelector('[data-index="'+selected+'"]')?.focus({preventScroll:true});
}
function move(id) {
  const el=$(id),value=offset(number(id));
  text(id+'Value',sign(value)+' ft');
  el.dataset.offset=value===0?'centered':'changed';
  el.style.setProperty('--lo',Math.min(50,50+number(id)*.625)+'%');
  el.style.setProperty('--hi',Math.max(50,50+number(id)*.625)+'%');
  const label=!value?'0 ft':fmt(Math.abs(value))+' ft '+(id==='side'?value<0?'left':'right':value<0?'below':'above');
  el.setAttribute('aria-valuetext',label);el.title=label;
}
function aircraftLights(contact){
  const mask=contact?.exterior?.[0];
  if(contact?.cached||!Number.isInteger(mask)||mask<1||mask===9999)return '';
  const dot=(x,y,color,r=1.8)=>'<circle cx="'+x+'" cy="'+y+'" r="'+r+'" fill="'+color+'" stroke="#061829" stroke-width=".65"/>';
  // Static indicators for reported switch states. No simulated flash timing.
  return '<g class="aircraft-lights">'+
    (mask&1?dot(-11,3,'#ff424e')+dot(11,3,'#26ff82')+dot(0,11,'white',1.25):'')+
    (mask&2?dot(0,0,'#ff4141'):'')+
    (mask&16?dot(-13,6,'white',1.3)+dot(13,6,'white',1.3):'')+
    (mask&4?dot(-4,-5,'#fff6bb')+dot(4,-5,'#fff6bb'):'')+
    (mask&8?dot(0,-12,'#fff6bb',1.5):'')+'</g>';
}
function draw(s,g,p,trend) {
  const rot=trackUp && g && !s.ground?g.track:0;
  const ang=(s.track-rot)*rad;
  const polar=(a,r)=>[Math.sin(a*rad)*r,-Math.cos(a*rad)*r];
  const compass=[];
  for(let i=0;i<360;i+=5){
    const major=i%30===0,[x,y]=polar(i-rot,major?82:i%10?87:85),[u,v]=polar(i-rot,90);
    compass.push('<path d="M'+x+' '+y+' L'+u+' '+v+'" stroke="'+(major?'#7b9fb7':'#43617a')+'" stroke-width="'+(major?1.5:1)+'"/>');
    if(i%90===0){
      const [tx,ty]=polar(i-rot,101);
      compass.push('<text x="'+tx+'" y="'+(ty+4)+'" fill="'+(!i?'#b3e4ff':'#8ba8bf')+'" font-size="12" font-weight="600" text-anchor="middle">'+'NESW'[i/90]+'</text>');
    }
  }
  $('rose').innerHTML='<circle r="90" stroke="#41607a" stroke-width="1" fill="#10273b"/><circle r="45" stroke="#37566f" stroke-dasharray="3 4" stroke-width="1"/><path d="M0 -88V88M-88 0H88" stroke="#2e4b62" stroke-width="1"/>'+compass.join('');
  text('orientation',trackUp && !s.ground?'Track ↑':'N ↑');
  $('orientation').setAttribute('aria-pressed',trackUp);
  $('orientation').disabled=!g||s.ground;
  if(!g){
    $('marks').innerHTML='<text y="4" text-anchor="middle" fill="#aec5d8" font-size="13">'+(s.lost?'Signal lost':'No position')+'</text>';
    text('scale','');return;
  }
  const moving=trend.forecast;
  const scale=Formation.mapScale(s,g,p,moving);
  const units=90/(scale*nm);
  const xy=(f,r)=>[(f*Math.sin(ang)+r*Math.cos(ang))*units,(-f*Math.cos(ang)+r*Math.sin(ang))*units];
  const [x,y]=xy(s.f,s.r),[a,b]=xy(s.routeSlot?.[0]??-p.behind*nm,s.routeSlot?.[1]??p.right),[u,v]=xy(s.f+s.vf*10,s.r+s.vr*10);
  const jet=(x,y,course,color,size,lights='')=>'<g transform="translate('+x+' '+y+') rotate('+(course-rot)+')" color="'+color+'"><use href="#i-jet" x="'+(-size/2)+'" y="'+(-size/2)+'" width="'+size+'" height="'+size+'"/>'+lights+'</g>';
  const trail=xy(65/units,0);
  let marks=s.apron?'':'<path d="M0 0 L'+trail.join(' ')+'" stroke="#76d2fc" stroke-width="1" stroke-dasharray="3 4" opacity=".65"/>';
  if(!s.apron&&routeMode&&s.path?.length>1&&!s.orbit)
    marks+='<polyline points="'+s.path.map(pair=>xy(...pair).join(',')).join(' ')+'" stroke="var(--mint)" stroke-width="1.7" fill="none" opacity=".86">'+(yes('showTips')?'<title>Recorded lead track</title>':'')+'</polyline>';
  if(!s.apron&&s.orbit){
    marks+='<circle r="'+s.radius*nm*units+'" stroke="var(--mint)" stroke-width="1.5" stroke-dasharray="5 4"/>';
  } else if(!s.apron && !s.routeBuilding && !s.unknown) {
    marks+'<path d="M'+x+' '+y+' L'+a+' '+b+'" stroke="var(--mint)" stroke-width="1.1" stroke-dasharray="2 4" opacity=".8"/>';
    const side=g.error<100?26:18;
    marks+='<rect x="'+(a-side/2)+'" y="'+(b-side/2)+'" width="'+side+'" height="'+side+'" rx="3" stroke="var(--mint)" stroke-width="1.7" stroke-dasharray="4 2" fill="#65d79e19"/>';
  }
  if(moving && Math.hypot(x-u,y-v)>11){
    marks+='<path d="M'+x+' '+y+' L'+u+' '+v+'" stroke="var(--gold)" stroke-width="1.5"/><circle cx="'+u+'" cy="'+v+'" r="4" stroke="var(--gold)" stroke-width="1.5" fill="#112639">'+(yes('showTips')?'<title>Your relative position in 10 s</title>':'')+'</circle>';
  }
  const contact=live?.rows?.find(r=>r.key===live.selectedKey);
  const nose=s.nose??s.track, ownNose=s.ownNose??g.track;
  $('marks').innerHTML=marks+jet(0,0,nose,'var(--cyan)',26,aircraftLights(contact))+jet(x,y,ownNose,'var(--gold)',23);
  document.querySelectorAll('.legend svg').forEach((el,i)=>el.style.transform='rotate('+((i?ownNose:nose)-rot)+'deg)');
  text('scale',scale+' NM');
  $('scale').title='Outer ring radius. Inner ring is half this distance.';
  $('map').setAttribute('aria-label','Lead at centre, your aircraft '+range(g.distance)+' away. Outer ring '+scale+' NM.');
}
function drawTrend(s,g,trend) {
  const visible=trend.forecast;
  $('trend').title=trend.tip+' Click for details.';
  $('trend').dataset.open=trend.measured&&g.closing<0;
  $('trend').dataset.measured=trend.measured;
  $('vector').hidden=!visible;
  $('vector').style.display=visible?'':'none';
  if(!trend.measured){
    text('trendRate',trend.label);
    text('trendProjection',s.orbit&&Number.isFinite(s.radius)?s.radius.toFixed(2)+' NM':'');return;
  }
  const closing=g.closing>0,ft=Math.round(g.after-g.distance);
  text('trendRate',(closing?'Closing ':'Opening ')+fmt(Math.abs(g.closing))+' ft/s');
  if(!visible){text('trendProjection','');return}
  text('trendProjection',sign(ft)+' ft / 10 s');
  const end=86+Math.sign(ft)*clamp(Math.abs(ft)/5,17,79);
  const signX=ft<0?-1:1, color=closing?'var(--mint)':'var(--gold)';
  const x=end-8*signX;
  $('vector').innerHTML='<path d="M3 8H169" stroke="#35516a"/><path d="M86 8 H'+end+' M'+(x-4*signX)+' 4 L'+x+' 8 l'+(-4*signX)+' 4" stroke="'+color+'" stroke-width="1.6"/><circle cx="86" cy="8" r="3" fill="'+color+'"/><circle cx="'+end+'" cy="8" r="4" fill="var(--scope)" stroke-width="1.5" stroke="'+color+'"/>';
}
function reason(s,p,g) {
  if(s.appOnly)return 'Connected to WingMan. No live position available.';
  if(s.ground)return 'Take off and climb to 500 ft AGL';
  if(s.lost)return 'Waiting for fresh lead data';
  if(!g)return 'No usable position';
  if(s.speedIssue)return s.speedIssue;
  if(!yes('alt')&&!yes('heading')&&!yes('speed'))return 'Choose a control axis';
  if(document.querySelector('input[type=number]:enabled:invalid')||[...document.querySelectorAll('input[type=number]:enabled')].some(i=>i.value===''))return 'Check the highlighted settings';
  if(p.min>=p.max)return 'Minimum IAS must be below '+p.max+' kt';
  if(yes('circleBelow')&&s.agl==null)return 'Lead AGL unavailable';
  if(!s.orbit&&!p.behind&&!p.right&&!p.height)return 'Choose a non-zero separation';
  return '';
}
function setMode(value,line) {
  mode=value;if(line)writeLog(line);drawList();render();
}
// Keep read-only measurements separate from the editable profile values.
function showSpeedLimits(manual,ias,mach){
  for(const [field,reading,value,digits] of [['maxIas','poleIas',ias,1],['maxMach','poleMach',mach,3]]){
    const input=$(field),output=$(reading);
    input.hidden=input.disabled=!manual;
    output.hidden=manual;
    const label=Number.isFinite(value)?value.toFixed(digits):'—';
    if(output.textContent!==label)output.textContent=label;
  }
}
function render(){
  if(isNative&&!live)return;
  const s=data(),p=prefs();
  showSpeedLimits(yes('manual'),live?live.redlineIas:320,live?live.redlineMach:.82);
  $('samples').hidden=$('samples').disabled=$('smoothing').value==='auto';
  $('circleHeight').disabled=!yes('circleBelow');
  $('autoVs').disabled=!yes('alt');
  $('maxVs').disabled=!yes('alt')||!yes('autoVs');
  if(!live){
  s.orbit=yes('circleBelow') && s.agl!=null && s.agl<=number('circleHeight');
  const radius=orbitRadius(Math.max(215,Math.min(p.max,number('circleIas'))*1.04),12);
  s.radius=Math.max(p.behind,radius);
  }
  $('side').disabled=$('height').disabled=s.orbit;
  for(const name of ['side','height'])move(name);
  if(s.orbit){
    text('sideValue','Held');text('heightValue',fmt(number('circleHeight'))+' ft');
  }
  text('slotLabel',s.orbit?'Orbit':'Slot');
  text('spacingLabel',s.orbit?'Radius':'Behind');
  const hz=s.src===wing && !s.lost && mode==='active'?(s.irregular?8:10):1;
  const positions=live||s.label?[]:Array.from({length:30},(_,i)=>{
    const at=(i-29)/hz;
    const stamp=at+(s.irregular && i%4===0 ? .025 : 0);
    const d=at*(s.gs+(s.conflict?65:0))*kt;
    return {t:stamp,n:d*Math.cos(s.track*rad),e:d*Math.sin(s.track*rad)};
  });
  const speed=live||s.label||s.lost?null:Formation.speedCheck(positions,s.src===wing?s.gs:null,s.turning);
  if(speed?.gs!=null){
    s.vf+=(s.gs-speed.gs)*kt;
    s.gs=speed.gs;
  }else if(speed)s.speedIssue=speed.source;
  const g=s.label||s.lost ? null : geometry(s,p);
  const blocked=live?(s.label?'Waiting for data':''):reason(s,p,g);
  if(!live&&blocked&&mode==='active'){
    mode=s.lost&&yes('autoResume')?'waiting':'idle';writeLog('Commands stopped. '+blocked+'.');drawList();
  }
  const busy=mode!=='idle';
  const times=positions.map(sample=>sample.t);
  const smoothing=g&&!live?sampleWindow(g.distance/nm,times,$('samples').disabled?null:clamp(number('samples')||3,3,30),band,s.turning):null;
  band=smoothing?.band;
  const trend=Formation.rangeTrend(s,g);
  const trendKey=[live?.selectedKey??picked,mode,s.rate??live?.simRate??1].join('/');
  const etaKey=[trendKey,p.behind,p.height,p.right,p.maxVs,p.altitude,p.autoVs,routeMode].join('/');
  const now=performance.now()/1000;
  if(live){
    const measured=trendGate.ready(trend.measured,trendKey,now);
    if(trend.measured&&!measured){
      trend.measured=false;trend.label='Gap change —';trend.tip='Waiting for steady measurements.';
    }
    if(!forecastGate.ready(trend.forecast,trendKey,now)&&trend.forecast){
      trend.forecast=false;trend.tip='Waiting for steady measurements.';
    }
  }
  latest={s,p,g,smoothing,hz,blocked,speed,trend};
  for(const id of ['target-name','miniName'])$(id).toggleAttribute('data-verbatim',!live||!!live.selectedKey||s.name!=='Select a lead');
  text('target-name',s.name);
  text('target-detail',s.appOnly?'WingMan · In app':[s.type,s.lost?'Signal lost':s.label?'Name only':s.src].filter(Boolean).join(' · '));
  $('presets').disabled=s.orbit;
  if(!$('app').classList.contains('compact')){draw(s,g,p,trend);drawTrend(s,g,trend)}
  const metric=(id,label,value)=>$(id).innerHTML=label+'<b>'+value+'</b>';
  const manualRate=s.rate!=null&&s.rate!==1;
  const back=manualRate?Formation.catchUp(s,g,p,live?live.ownAgl:14000).find(c=>c.rate===s.rate):null;
  const etaAllowed=!!g&&!blocked&&!s.orbit&&!s.ground&&!g.reason;
  const showEta=live?etaGate.ready(etaAllowed,etaKey,now):etaAllowed;
  latest.etaSettling=etaAllowed&&!showEta;
  const estimate=manualRate?back?.until:showEta?g.seconds:null;
  const eta=duration(etaClock.read(estimate,etaKey,now,!!live));
  text('eta',eta);$('eta').classList.toggle('long',eta.length>5);
  text('etaTitle',manualRate?'1× in':s.orbit?'Orbit':'Slot ETA');
  $('etaTitle').insertAdjacentHTML('beforeend',icon('info'));
  $('distance').innerHTML=g?(g.distance/nm).toFixed(2)+' <small>NM</small>':'—';
  let timesLine;
  if(manualRate){
    timesLine=back?'To 5 NM before slot':'Return to 1×';
  } else if (s.orbit && !blocked) {
    text('eta','↻');timesLine='Lead '+fmt(s.agl)+' ft AGL';
  } else {
    const validHeight=g&&!blocked&&!s.ground&&!s.paused&&!s.unavailable&&!s.lost&&g.vertical!=null;
    const horizontal=showEta||g&&!blocked&&!s.ground&&['Height not closing','Climb paused'].includes(g.reason);
    latest.horizontal=duration(horizontal?g.horizontal:null);
    latest.vertical=(validHeight&&g.planned?'~':'')+duration(validHeight?g.vertical:null);
    timesLine='Position '+latest.horizontal+'|Height '+latest.vertical;
  }
  $('times').replaceChildren(...timesLine.split('|').map(line=>{const el=document.createElement('span');el.textContent=line;return el}));
  $('times').classList.toggle('warning',manualRate&&!back);
  if(g){
    metric('along',s.f>0?'Ahead':'Behind',range(Math.abs(s.f)));
    metric('across',s.r<0?'Left of lead':s.r>0?'Right of lead':'On track',fmt(Math.abs(s.r))+' ft');
    metric('altitude',s.z<0?'Below lead':s.z>0?'Above lead':'Level',fmt(Math.abs(s.z))+' ft');
  }else ['along','across','altitude'].forEach(id=>text(id,''));
  text('miniName',s.name);text('miniRange',g?range(g.distance):'—');
  text('miniHeight',g?sign(s.z)+' ft':'—');text('miniEta',manualRate?'1× in '+eta:s.orbit?'Orbit':'ETA '+eta);
  extras(s,g,p);
  if(live){renderDesktop(s,g,p);return}
  $('follow').disabled=!busy&&(!!blocked||s.rate>1);
  $('follow').dataset.stop=busy;
  $('follow').innerHTML=icon(busy?'stop':'target')+(mode==='waiting'?'Cancel resume':busy?'Stop following':s.orbit?'Start circling':'Follow user');
  if(yes('observeOnly'))$('follow').innerHTML=icon(busy?'stop':'target')+(busy?'Stop preview':'Preview flight');
  $('follow').title=busy?'Stop commands. Leave selectors unchanged.':blocked||'Demo only. No connection to MSFS.';
  let phase=mode==='active'?'Following '+s.name:'Ready to follow',why='Preview · No commands sent',kind=busy?'good':'';
  if(blocked){
    phase=mode==='waiting'?'Waiting for '+s.name:'Follow unavailable';why=blocked;kind='warn';
  }else if(!busy){
    if(s.orbit){phase='Ready to circle';why='Radius '+s.radius.toFixed(2)+' NM · '+fmt(number('circleHeight'))+' ft AGL';}
    else if(g?.inPlace)why='Already in position';
  }else if(s.orbit){
    phase='Circling '+s.name;why=(s.radius>p.behind?'Widened to ':'Radius ')+s.radius.toFixed(2)+' NM · '+fmt(number('circleHeight'))+' ft AGL';
  }else if(s.ahead){phase='Ahead hold';why='Holding course until the lead is ahead';kind='warn'}
  else if(s.climbCap===0&&p.altitude&&p.autoVs){phase='Climb paused';why='V/S 0 · Recovering airspeed';kind='warn'}
  else if(s.atCap&&yes('speed')&&!yes('manual')){phase='At speed limit';why='Lead is still pulling away';kind='warn'}
  else if(s.turning){phase='Lead turning';why='ETA paused until the track settles'}
  else if(g.inPlace){phase='In formation';why='Holding position with '+s.name}
  else why='Joining formation · '+sampleCount(smoothing.count);
  const mcp=s.manualVs&&mode==='active'&&!yes('observeOnly')&&p.autoVs&&p.altitude?{
    instruction:'Select V/S on the MCP.',
    items:[['ap','CMD'],...yes('speed')?[['at','A/T ARM'],['speed','IAS/MACH']]:[],
      ...yes('heading')?[['heading','HDG SEL']]:[],['vertical','V/S']]
      .map(([key,label])=>({key,label,state:key==='vertical'?'required':'ok'}))
  }:null;
  if(mcp){phase='Check MCP';why='Waiting for V/S';kind='warn'}
  if(yes('observeOnly')&&mode==='active'){phase='Read only · '+s.name;why='No commands sent'}
  if(s.rate>1){phase='Manual · '+s.rate+'×';why='Return to 1× to follow';kind='warn'}
  text('phase',phase);text('why',why);$('state').dataset.kind=kind;$('state').title=phase+' · '+why+' · Flight details';
  text('sampleReading',smoothing?sampleCount(smoothing.count)+' · '+smoothing.span.toFixed(1)+' s':'');
  $('limits').innerHTML='IAS <b>'+(Number.isFinite(p.min+p.max)?p.min+'–'+p.max:'—')+' kt</b> '+p.source+icon('right');
  text('speedReading',Number.isFinite(p.max)?p.source+' · '+p.max+' kt':'Review limits');
  text('circleReading',yes('circleBelow')&&Number.isFinite(number('circleHeight'))?'Resume above '+fmt(number('circleHeight')+100)+' ft AGL':'');
  // Readback is a cockpit observation. Changing a WingMan option cannot change the reported mode.
  displayModes(!s.ground,!s.ground&&!s.orbit&&!s.manualVs);
  // Illustration only. The Windows client always uses the flight computer's solution.
  const samplePlan=mode==='active'&&!blocked&&g?{ias:clamp(260,p.min,p.max),mach:.5,
    magneticHeading:s.track,altitudeFeet:12000+p.height,verticalSpeedFpm:s.climbCap===0?0:Math.round(clamp((s.leadVs||0)+g.dz*1.5,-p.maxVs,p.maxVs))}:null;
  renderPilotGuide({mode:yes('observeOnly')&&mode==='active'?'observing':mode,plan:samplePlan,why:blocked,mcp,
    selectedKey:s.name,canFollow:!blocked,pilotAction:s.manualHeading&&mode==='active'&&yes('heading')?'Press the heading knob to select HDG SEL.':null});
}
function scenario(){
  const which=$('scene').value;
  routeMode=which==='route';
  if(routeMode)$('behind').value=1;
  $('returnSignal').hidden=which!=='lost';
  picked=0; band=undefined;filter='all';$('circleBelow').checked=which==='orbit';
  if(which==='orbit'){$('circleHeight').value=1000;$('behind').value='1.0'}
  if(which==='stable'||which==='join'){
    $('behind').value='0.1';$('height').value=$('side').value=0;
  }
  if(which==='climb'){$('autoVs').checked=$('alt').checked=true;$('height').value=0}
  if(which==='ng3')$('autoVs').checked=$('alt').checked=true;
  if(which==='lost'){
    mode=yes('autoResume')?'waiting':'idle';
    writeLog('Signal lost. Commands stopped.'+(mode==='waiting'?' Waiting for the same lead.':' Resume manually.'));
  } else mode=which==='rate'||which==='ground'||which==='join'?'idle':'active';
  applyFilter();
}
function applyFilter(){
  document.querySelectorAll('.filter').forEach(b=>b.setAttribute('aria-pressed',b.dataset.filter===filter));
  drawList();render();
}
document.querySelectorAll('.filter').forEach(b=>b.onclick=()=>{filter=b.dataset.filter;applyFilter()});
$('sort').onclick=()=>{byName=!byName;text('sort',byName?'Name ↑':'Range ↑');drawList()};
$('scene').onchange=scenario;
$('returnSignal').onclick=()=>{
  const resume=mode==='waiting'&&yes('autoResume')&&picked===0;
  $('returnSignal').hidden=true;$('scene').value='join';
  const s=data(),p=prefs();
  const ok=resume&&!reason(s,p,geometry(s,p));
  setMode(ok?'active':'idle',ok?'Fresh data from Albatross. Following resumed.':'Signal restored. Following remains off.');
};
$('reset').onclick=()=>location.replace(location.href.split('#')[0].split('?')[0]+'?reset='+Date.now());
$('orientation').onclick=()=>{trackUp=!trackUp;render()};
$('sharing').onchange=()=>{
  $('followers').hidden=!yes('sharing');$('private').hidden=yes('sharing');
  writeLog(yes('sharing')?'Your aircraft is followable.':'Sharing off. Observer position still sent to the relay.');
};
$('pin').onclick=()=>$('pin').setAttribute('aria-pressed',$('pin').getAttribute('aria-pressed')!=='true');
$('follow').onclick=()=>mode==='idle'?setMode('active','Following '+data().name+'.'):setMode('idle','Following stopped. No further commands.');
$('autoResume').onchange=()=>{
  if(!yes('autoResume')&&mode==='waiting')setMode('idle','Automatic resume cancelled.');
};
function advanced(open){
  $('advanced').hidden=!open;$('more').setAttribute('aria-expanded',open);
  $('more').title=open?'Hide settings':'More settings';
  $('more').setAttribute('aria-label',$('more').title);
}
$('more').onclick=()=>advanced($('advanced').hidden);
$('limits').onclick=()=>{advanced(true);WindowView.settings(1);$('minIas').focus({preventScroll:true})};
for(const id of ['height','side']){
  const input=$(id);
  input.onpointerup=e=>{
    const rect=input.getBoundingClientRect();
    const delta=id==='side'?e.clientX-rect.x-rect.width/2:e.clientY-rect.y-rect.height/2;
    if(Math.abs(delta)<=6){input.value=0;render()}
  };
  input.onkeydown=e=>{
    if(e.key==='0'){e.preventDefault();input.value=0;render()}
  };
}
for(const input of document.querySelectorAll('#advanced input:not(#autoUpdate,#showTips),#tracking input,#smoothing')){
  input.oninput=render;
  if(input.type==='number'){
    input.required=true;
    input.onchange=()=>{
      if(!input.validity.valid)input.reportValidity();
      render();
    };
  }
}
document.onkeydown=e=>{
  if(e.key==='Escape'&&mode!=='idle'&&!$('dialog').open){e.preventDefault();setMode('idle','Following stopped by pilot.')}
};

function show(title,html) {
  WindowView.newDialog();text('dialogTitle',title);$('body').innerHTML=html;
  if(!$('dialog').open)$('dialog').showModal();
}
const sampleCount=n=>n===1?'1 sample':n+' samples';
const pair=(label,value)=>'<div class="pair"><span>'+label+'</span><b>'+value+'</b></div>';
const close=()=>$('dialog').close();
$('close').onclick=close;
$('identity').onclick=()=>{
  show('Pilot name','<input id="name" aria-label="Pilot name" type="text" maxlength="24"><p>Renaming stops following and reconnects the relay.</p><button class="primary" id="saveName">Save</button>');
  $('name').value=live?.pilot??$('pilot').textContent;$('name').select();
  $('saveName').onclick=()=>{
    const name=$('name').value.trim();if(!name)return;
    if(name!==$('pilot').textContent){$('pilot').toggleAttribute('data-verbatim',true);text('pilot',name);setMode('idle','Pilot name changed. Reconnecting.')}
    close();
  };
  $('name').onkeydown=e=>{if(e.key==='Enter')$('saveName').click()};
};
$('messages').onclick=()=>{
  unread=0;$('unread').hidden=true;
  show('Messages',messages.length?messages.map(m=>'<p><b>'+m.clock+'</b> · '+m.line+'</p>').join(''):'<p>No messages this session.</p>');
};
$('presets').onclick=()=>{
  const presets=[['Trail',.1,0,0],['Left echelon',.1,-300,0],['Right echelon',.1,300,0],['Left abeam',0,-500,0],['Right abeam',0,500,0],['Air train',5,0,0]];
  if(saved)presets.unshift(['My formation',...saved]);
  show('Formation presets','<p>Behind · Lateral · Height. Changes take effect immediately.</p>'+presets.map(([label,back,side,h],i)=>
    '<button class="choice" data-preset="'+i+'">'+label+'<small>'+back.toFixed(1)+' NM · '+sign(side)+' ft · '+sign(h)+' ft</small></button>').join('')+
    '<button class="primary" id="savePreset">Remember this position</button>');
  document.querySelectorAll('[data-preset]').forEach(b=>b.onclick=()=>{
    const [,back,side,h]=presets[+b.dataset.preset];
    $('behind').value=back.toFixed(1);$('side').value=step(side);$('height').value=step(h);render();if(live)saveOptions();close();
  });
  $('savePreset').onclick=()=>{
    const p=prefs();saved=[p.behind,p.right,p.height];close();writeLog('Formation saved for this session.');
  };
};
let saved;
function flightDetails(){
  const {s,p,g,blocked}=latest;
  const section=g?pair('Ground speed · you / lead',fmt(g.gs)+' / '+fmt(s.gs)+' kt')+
    pair('True track · you / lead',heading(g.track)+' / '+heading(s.track))+
    pair('V/S · you / lead',sign(s.vs)+' / '+sign(s.leadVs)+' ft/min')+
    (s.orbit?pair('Requested / effective radius',p.behind.toFixed(1)+' / '+s.radius.toFixed(2)+' NM')+
    '<p>Radius accounts for the example speed, wind and a nominal 20° bank. Slot ETA is suspended during circling.</p>':
    pair('Along / across correction',sign(g.df)+' / '+sign(g.dr)+' ft')+
    pair('Height correction',sign(g.dz)+' ft')+
    (blocked?'<p>'+blocked+'</p>':g.reason?'<p>'+g.reason+'. No reliable arrival time at this motion.</p>':
    pair('Horizontal time to slot',duration(g.horizontal))+pair('Height time',duration(g.vertical))+
    '<p>ETA is the longer of the two times. Both changes can happen together. '+(g.planned?'~ uses planned relative V/S because the current motion is not closing the height gap.':'Based on current relative motion and the selected V/S limit.')+' Timing changes as either aircraft manoeuvres.</p>')):'<p>'+blocked+'</p>';
  show('Flight details · '+s.name, section+'<p>Offsets follow the lead’s track. The dashed square marks the requested position. The open circle projects relative motion ten seconds ahead.</p>'+
    '<p>Simulator example only. Check AP, speed mode and autothrottle in your cockpit.</p>');
}
$('state').onclick=$('etaDetail').onclick=flightDetails;
$('samplesInfo').onclick=()=>{
  const active=latest.smoothing,speed=latest.speed;
  show('Position smoothing','<p>Auto at 10 Hz. Range is the distance between aircraft.</p>'+pair('Up to 0.5 NM','3 samples')+pair('0.5–2 NM','5 samples')+pair('2–10 NM','8 samples')+pair('Over 10 NM','12 samples')+
    '<p>Auto aims for 1.1 s, minimum 3 samples, maximum 5 in turns. A 10% margin prevents frequent switching.</p>'+
    (active?pair('Position · requested / used',active.requested+' / '+active.count)+
      pair('Speed check',sampleCount(speed.count)+' · '+speed.span.toFixed(2)+' s')+
      pair('GS from positions',speed.derived==null?'—':speed.derived.toFixed(1)+' kt')+
      pair('Speed source',speed.source):'')+
    '<p>Nearby traffic updates at about 1 Hz. Follow a WingMan pilot in this demo to see 10 Hz.</p>');
};
$('redline').onclick=()=>show('Airspeed limits',pair('Active ceiling',latest.p.max+' kt · '+latest.p.source)+
  '<p>MSFS supplies the upper speed limit when available. This example uses a 320 kt redline minus 3 kt. Minimum IAS is a pilot setting. A reliable lower tape limit is not always available.</p>'+
  '<p>Manual maximum uses the lower of your IAS and Mach caps at current pressure. In this example atmosphere, Mach '+number('maxMach').toFixed(2)+' equals about '+fmt(cas(number('maxMach'),73600))+' kt IAS. Changing one cap leaves the other intact.</p>');
$('circleRule').onclick=()=>show('Circling','<p>At or below '+fmt(number('circleHeight'))+' ft above the ground, the other pilot triggers a clockwise circle. WingMan uses the ground under that plane to set your height.</p>'+
  '<p>Resume above '+fmt(number('circleHeight')+100)+' ft AGL when the other plane has a clear direction and moves faster than 40 knots. WingMan needs its height above ground (AGL). Watch for hills on your route.</p>');
$('ap').onclick=$('connection').onclick=()=>{
  const {s}=latest;
  show('Aircraft & connection',pair('Simulator','MSFS 2024 · Demo')+pair('Adapter','Standard SimConnect')+
    pair('AP master',modeState(!s.ground))+pair('Vertical speed mode',modeState(!s.ground&&!s.orbit))+pair('Autothrottle',s.ground?'Off':'Armed')+
    (s.ground?'':pair('Selected speed',s.orbit?'200 kt':s.atCap?'317 kt':'260 kt')+
      pair('Selected heading',s.orbit?'117°':'032°')+
      pair('Selected altitude',s.orbit?'1,500 ft':s.climbCap===0?'10,000 ft':'12,000 ft')+
      pair('Selected V/S',s.orbit||s.climbCap===0?'0 ft/min':'+700 ft/min'))+
    pair('Requested outputs',['speed','heading','alt'].filter(yes).map(k=>k==='alt'?'altitude':k).join(', ')||'None')+
    pair('Lead data',s.label||s.lost?'Unavailable':latest.hz+' Hz · '+s.src)+pair('Relay round trip','24 ms')+
    '<p>Armed does not confirm active speed control. WingMan leaves AP master and autothrottle to you. Escape stops further commands while the app has focus.</p>');
};
$('diagnostics').onclick=()=>show('Traffic diagnostics',pair('List updates','1 Hz')+pair('MSFS scan','Every 5 s')+pair('Lead source',data().src)+pair('Position',latest.g?latest.hz+' Hz':'Unavailable')+
  '<p>MSFS auto-scan includes AI and multiplayer. Following needs a position.</p>');
$('locateRuntime').onclick=()=>show('SimConnect','<p>Select WingMan’s client DLL in the desktop app. This preview loads or changes no files.</p>');
$('scan').onclick=()=>{
  text('scan','Scanning…');setTimeout(()=>{text('scan','Scan MSFS');writeLog('MSFS scan complete. Two local contacts.');},700);
};
const demoRelease=$('version').textContent.replace(/\d+$/,n=>Number(n)+1);
function finishUpdate(){
  clearInterval(updateTimer);updateTimer=undefined;
  $('updateActions').hidden=true;text('version',demoRelease);writeLog('Update completed in the demo. No files changed.');
}
function previewUpdate(){
  clearInterval(updateTimer);$('updateActions').hidden=false;
  const automatic=yes('autoUpdate');
  $('countdown').hidden=!automatic;$('install').hidden=false;$('skip').hidden=false;
  text('updateText',demoRelease+' · '+(automatic?'Update in':'Update available'));
  if(!automatic)return;
  const until=Date.now()+60000;
  function tick(){
    const left=Math.max(0,Math.ceil((until-Date.now())/1000));
    text('countdown',left+'s');$('countdown').dateTime='PT'+left+'S';
    if(!left)finishUpdate();
  }
  updateTimer=setInterval(tick,250);tick();
}
$('check').onclick=$('version').onclick=()=>{
  if(!$('updateActions').hidden)return;
  text('check','Checking…');$('check').disabled=$('version').disabled=true;
  setTimeout(()=>{
    text('check','Check for updates');$('check').disabled=$('version').disabled=false;
    if($('version').textContent===demoRelease){writeLog('No updates found.');return}
    previewUpdate();
  },600);
};
$('install').onclick=finishUpdate;
$('skip').onclick=()=>{
  clearInterval(updateTimer);updateTimer=undefined;$('updateActions').hidden=true;writeLog('Update skipped for now.');
};
$('autoUpdate').onchange=()=>{if(!$('updateActions').hidden)previewUpdate()};
// desktop.js starts the appropriate data source.
