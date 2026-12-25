'use strict';
// Hints do not touch flight settings or invoke the control they explain.
const Hints=(()=>{
  const topics={
    autoVs:["Automatic V/S","Let WingMan adjust your climb or descent to reach the selected height."],
    maxVs:["Max V/S","Limit how fast you climb or descend, in feet per minute."],
    assist:["Auto AP / A/T / V/S","WingMan can engage AP, arm A/T and select V/S. On the PMDG 737, Speed also enables automatic speedbrakes. Move the lever to take over."],
    minIas:["Minimum IAS","Set the lowest indicated speed WingMan may request. Choose a value for your aircraft."],
    manual:["Manual maximum","Use your own speed limits instead of the limit reported by MSFS."],
    maxIas:["IAS / Mach","Automatic shows the current speed limits. Manual shows your saved limits for this aircraft type."],
    ceiling:["Altitude ceiling","Set the highest altitude WingMan may request. A lower aircraft limit still applies."],
    circleBelow:["Circle below threshold","Circle when the lead is low. Resume following when the lead climbs clear of the threshold."],
    circleHeight:["Lead height (AGL)","Use the lead’s height above the ground below it. Following can resume 100 ft above this setting."],
    circleIas:["Circle IAS","Choose your indicated speed while circling. Speed limits still apply."],
    language:["Language","Change the language now. WingMan remembers it on this PC."],
    autoUpdate:["Automatic updates","A new update starts after 60 seconds. Choose Update now or Skip for now during the countdown."],
    showTips:["Tips & info","Show tooltips and info buttons. You can always open Help with F1."],
    check:["Check for updates","Check now, even when automatic updates are off."],
    scan:["Scan MSFS","Refresh nearby aircraft now. WingMan also scans automatically."],
    diagnostics:["Traffic diagnostics","Check how many aircraft WingMan sees and how much of the route it has recorded."],
    locateRuntime:["SimConnect","Choose SimConnect.dll manually if WingMan cannot find it."],
    sharing:["Followable","Your name is visible while connected. Turn this on to share your aircraft and let others follow you. When off, only the relay receives your position."],
    autoResume:["Auto-resume","Resume following the same pilot when fresh flight data returns. A manual stop stays in effect."],
    behind:["Behind","Set the distance behind the lead in nautical miles. In Route mode the distance follows the turns."],
    speed:["Speed","Adjust speed to reach and keep your chosen position."],
    heading:["Heading","Adjust magnetic heading to fly towards your chosen position."],
    alt:["Altitude","Match the lead’s height plus the offset you set with the vertical slider."],
    theme:["Appearance","Choose light or dark colours, or follow Windows automatically."],
    messages:["Messages","Review messages from this session."],
    pin:["Keep on top","Keep WingMan visible over other windows."],
    fullView:["Full","Show the pilot list and the radar side by side."],
    narrowView:["Narrow","Keep the radar. Click Pilots to pick a different lead."],
    compact:["Compact view","Show the flight status and pilot instructions in a small window."],
    toggleList:["Pilots & traffic","Show or hide the list without closing your settings."],
    favorite:["Favourite pilot","Use the star to keep this WingMan pilot at the top of the list."],
    side:["Left or right of lead","Use the arrow keys for small changes. Press 0 to centre the slider."],
    follow:["Follow user","Start or stop guidance for the selected pilot. In Read only, you fly."],
    filters:["Pilots & traffic","Choose which MSFS aircraft appear. WingMan pilots stay on the list."],
    more:["More settings","Open or close flight controls, speed limits and app preferences."],
    skip:["Skip for now","Skip this version for the rest of this session."],
    install:["Update now","Download the update now and restart WingMan when it is ready."],
    smoothing:["Smoothing","More position samples smooth out jumps. Fewer give a faster response. Auto uses fewer up close and more at a distance."],
    holdLast:["Last course · 45 s","Continue on estimated lead data for up to 45 seconds. Available with Auto-resume and Route off."],
    observeOnly:["Read only","You fly. WingMan shows you which settings to use. It does not move the controls."],
    dev:["Dev mode · auto-send","Dev mode sends flight data to the developer. It stays on after updates and on your next flight. You can fly alone."],
    identity:["Pilot name","Renaming stops following and reconnects the relay."],
    review:["Flight analysis","You are in position when you are within 150 ft of the square and within 50 ft of the chosen height. Time spent circling does not count."],
    presets:["Formation","Follow the same turns. Behind sets the distance along the route. Height follows the other pilot’s current height."],
    sort:["Pilots & traffic","Sort by pilot name or distance"],
    orientation:["Heading","North up or your own ground track up"],
    map:["Position","Blue is the pilot you follow. Yellow is you. The square is where you want to be (your slot). The open circle shows where you may be in 10 seconds."],
    height:["Height","Use the arrow keys for small changes. Press 0 to centre the slider."],
    trend:["Range","How fast the gap between planes changes. ETA is the time to the square."],
    state:["Flight details","Check the status beside the button. In Read only, you fly."],
    limits:["Airspeed","WingMan uses the lower of the two limits at your current altitude."],
    connection:["SimConnect","Open aircraft details. AP is the autopilot. V/S is vertical speed mode. A dash means no current data."],
    simRate:["Simulation rate","Use 1× to follow. Changing the speed of the sim can stop following. WingMan never changes it."],
    version:["Check for updates","Check now, even when automatic updates are off."],
    relay:["Relay","WingMan looks for nearby planes automatically. It needs a position to follow one."]
  };
  const existing={smoothing:'samplesInfo',maxIas:'redline',circleBelow:'circleRule',observeOnly:'readHelp',dev:'devHelp',trend:'trend'};
  const key='WingMan.preview.showTips';
  let hideTimer,showTimer,owner;
  function explain(id){
    if(existing[id])return $(existing[id]).click();
    const [label,body]=topics[id];
    show(label,'<p>'+safe(body)+'</p>');
  }
  function info(id,slot){
    const [label,tip]=topics[id];
    const b=existing[id]?$(existing[id]):document.createElement('button');
    if(!existing[id]){
      b.type='button';b.id=id+'Help';b.onclick=()=>explain(id);
    }
    b.classList.add('infoButton');b.dataset.topic=id;
    b.setAttribute('aria-label','Help · '+label);
    b.setAttribute('aria-haspopup','dialog');
    b.title=tip;b.innerHTML=icon('info');slot.append(b);
  }
  function hide(){
    clearTimeout(showTimer);clearTimeout(hideTimer);owner=null;
    $('quickInfo').hidden=true;
  }
  function set(on){
    $('showTips').checked=on;
    document.body.classList.toggle('noTips',!on);
    if(!on)hide();
    Languages.setTips(on);
  }
  function init(save){
    for(const label of document.querySelectorAll('.setting>label[for]')){
      const id=label.htmlFor,group=document.createElement('span');
      group.className='settingName';
      label.before(group);group.append(label);info(id,group);
      label.title=topics[id][1];
      if(!$(id).title)$(id).title=label.title;
    }
    $('maxMach').title=topics.maxIas[1];
    for(const id of ['language','autoUpdate','observeOnly','dev','showTips','check','scan','diagnostics','locateRuntime','sharing','autoResume']){
      const el=$(id),target=el.closest('label')||el;
      let group=target.closest('.dev');
      if(!group){
        group=document.createElement('div');target.before(group);group.append(target);
      }
      group.classList.add('withInfo');target.title=topics[id][1];
      info(id,group);
    }
    // A single pop-up serves the toolbar and instruments, keeping their
    // positions fixed. Keyboard users can press F1 on any mapped control.
    const quick=document.createElement('button');
    quick.type='button';quick.id='quickInfo';quick.hidden=true;
    quick.setAttribute('aria-haspopup','dialog');document.body.append(quick);
    quick.onclick=()=>{const id=owner?.dataset.hint;hide();if(id)explain(id)};
    quick.onpointerenter=()=>clearTimeout(hideTimer);
    quick.onpointerleave=()=>{if(document.activeElement!==quick)hide()};
    const deferHide=()=>{clearTimeout(showTimer);hideTimer=setTimeout(hide,230)};
    function reveal(node){
      if(!yes('showTips')||$('dialog').open||node===owner)return;
      hide();owner=node;
      showTimer=setTimeout(()=>{
        const rect=node.getBoundingClientRect();
        if(!rect.width||$('dialog').open)return hide();
        const [name,tip]=topics[node.dataset.hint];
        quick.innerHTML=icon('info')+'<span>'+safe(Languages.translate(name))+'</span>';
        quick.title=tip;
        quick.hidden=false;
        quick.style.left=Math.max(4,Math.min(innerWidth-quick.offsetWidth-5,rect.left+(rect.width-quick.offsetWidth)/2))+'px';
        quick.style.top=(rect.top>quick.offsetHeight+6?rect.top-quick.offsetHeight-2:rect.bottom+2)+'px';
      },500);
    }
    const toolbar=['identity','review','messages','theme','pin','fullView','narrowView','compact','toggleList','sort','favorite','presets','orientation','height','side','behind','speed','heading','alt','trend','state','limits','more','follow','connection','ap','simRate','version','check','install','skip','relay'];
    for(const id of toolbar){
      if($(id).closest('.withInfo'))continue;
      const node=$(id).closest('label')||$(id);
      node.dataset.hint=id==='ap'?'connection':id;
    }
    document.querySelector('.filters').dataset.hint='filters';
    $('map').dataset.hint='map';
    for(const node of document.querySelectorAll('[data-hint]')){
      node.addEventListener('pointerenter',()=>reveal(node));
      node.addEventListener('pointerleave',deferHide);
      node.addEventListener('focusin',()=>{if(!document.documentElement.classList.contains('pointer')&&(node.matches(':focus-visible')||node.querySelector(':focus-visible')))reveal(node)});
      node.addEventListener('focusout',deferHide);
      node.addEventListener('pointerdown',hide);
    }
    window.addEventListener('blur',hide);
    window.addEventListener('resize',hide);
    document.addEventListener('scroll',hide,true);
    document.addEventListener('keydown',e=>{
      if(e.key==='Escape')hide();
      if(e.key!=='F1')return;
      e.preventDefault();
      const id=e.target.closest('[data-hint]')?.dataset.hint||
        e.target.closest('.setting,.withInfo')?.querySelector('[data-topic]')?.dataset.topic;
      hide();
      if(id&&yes('showTips'))explain(id);else $('help').click();
    });
    $('showTips').onchange=()=>{
      const on=yes('showTips');set(on);
      if(save)save(on);else try{localStorage.setItem(key,on?'1':'0')}catch{}
      render();
    };
    if(!save)try{set(localStorage.getItem(key)!=='0')}catch{}
  }
  return {init,set};
})();
