'use strict';
// A display choice never changes the selected pilot, commanded axes or follow state.
const WindowView=(()=>{
  let layout='full', listPage=0, dialogPage=0, activeTab=0;
  let workHeight=Infinity, sendSize, lastSize='', frame, growth=0;
  const app=$('app'),columns=$('columns'),traffic=$('traffic'),dialog=$('dialog');
  const choices={full:$('fullView'),narrow:$('narrowView'),compact:$('compact')};
  function showList(open){
    if(layout==='narrow')app.classList.toggle('browsing',open);
    else if(layout==='full')columns.classList.toggle('no-list',!open);
    const expanded=layout==='narrow'?open:!columns.classList.contains('no-list');
    $('toggleList').setAttribute('aria-expanded',expanded);
    $('toggleList').querySelector('span').textContent=layout==='narrow'?(open?'Back':'Pilots'):expanded?'Hide list':'Show list';
    schedule();
  }
  function choose(name){
    layout=name;
    for(const [key,button] of Object.entries(choices))button.setAttribute('aria-pressed',name===key);
    app.classList.toggle('compact',name==='compact');
    app.classList.toggle('narrow',name==='narrow');
    app.classList.remove('browsing');
    showList(name==='full'&&!columns.classList.contains('no-list'));
    settings(activeTab);
  }
  function settings(index){
    activeTab=clamp(index,0,3);
    // Keep the flight controls visible when the work area is short.
    $('advanced').classList.toggle('tabbed',layout==='narrow'||workHeight<925);
    Array.from($('settingsNav').children).forEach((el,i)=>{
      el.setAttribute('aria-pressed',i===activeTab);
      $('advanced').children[i].classList.toggle('selected',i===activeTab);
    });
    schedule();
  }
  function pager(id,go){
    const bar=$(id);
    bar.innerHTML='<button aria-label="Previous page" title="Previous page">'+icon('right')+'</button>'+
      '<span></span><button aria-label="Next page" title="Next page">'+icon('right')+'</button>';
    bar.firstChild.onclick=()=>go(-1);
    bar.lastChild.onclick=()=>go(1);
  }
  function pages(id,index,count){
    const bar=$(id);
    bar.hidden=count<=1;
    bar.firstChild.disabled=index===0;
    bar.lastChild.disabled=index>=count-1;
    const label=(index+1)+' / '+count;
    if(bar.children[1].textContent!==label)bar.children[1].textContent=label;
  }
  function paginateTraffic(){
    if(!traffic.clientHeight)return;
    const n=traffic.children.length, rows=Math.max(1,Math.floor(traffic.clientHeight/42));
    const count=Math.max(1,Math.ceil(n/rows));
    listPage=clamp(listPage,0,count-1);
    for(let i=0;i<n;i++){
      const hidden=Math.floor(i/rows)!==listPage;
      if(traffic.children[i].hidden!==hidden)traffic.children[i].hidden=hidden;
    }
    pages('trafficPages',listPage,count);
  }
  function paginateDialog(){
    if(!dialog.open)return 0;
    const body=$('body'),bar=$('dialogPages');
    const limit=isNative?clamp(workHeight-22,420,620):Math.max(300,Math.min(innerHeight-24,620));
    bar.hidden=true;
    const children=Array.from(body.children);
    for(const item of children)item.classList.remove('otherPage');
    if(dialog.offsetHeight<=limit){
      dialogPage=0;
      return dialog.offsetHeight+20;
    }
    // Page whole controls or paragraphs. Keep event handlers and edited inputs intact.
    bar.hidden=false;
    const capacity=limit-(dialog.offsetHeight-body.clientHeight)-parseFloat(getComputedStyle(body).paddingTop);
    const gap=parseFloat(getComputedStyle(body).rowGap);
    let next=0,used=0,chosen=null;
    const groups=children.map(item=>{
      if(!item.offsetHeight)return -1;
      const h=item.getBoundingClientRect().height;
      if(used&&used+gap+h>capacity){next++;used=0}
      used+=h+(used?gap:0);
      if(item.contains(document.activeElement))chosen=next;
      return next;
    });
    dialogPage=clamp(chosen??dialogPage,0,next);
    children.forEach((item,i)=>item.classList.toggle('otherPage',groups[i]>=0&&groups[i]!==dialogPage));
    pages('dialogPages',dialogPage,next+1);
    return Math.max(limit,dialog.offsetHeight)+20;
  }
  function followers(){
    const box=$('followers'),more=$('moreFollowers');
    more.hidden=true;
    if(box.hidden||layout==='compact')return;
    const people=Array.from(box.querySelectorAll('b'));
    // Bound layout measurements even in a busy room.
    const shown=Math.min(people.length,6);
    people.forEach((person,i)=>person.hidden=i>=shown);
    if(shown===people.length&&box.scrollWidth<=box.clientWidth+1)return;
    more.hidden=false;
    more.textContent='+'+(people.length-shown);
    for(let i=shown-1;i>=0;i--){
      people[i].hidden=true;
      more.textContent='+'+(people.length-i);
      if(box.scrollWidth<=box.clientWidth+1)break;
    }
  }
  function measure(){
    frame=0;
    if(isNative&&!live)return;
    followers();
    const dialogHeight=paginateDialog();
    // Only the map and list grow. Exclude that spare space from the minimum.
    const extra=columns.offsetHeight?growth:0;
    const height=app.offsetHeight-extra;
    const next=isNative&&layout!=='compact'?Math.max(0,innerHeight-height):0;
    if(next!==growth){growth=next;app.style.setProperty('--growth',growth+'px')}
    paginateTraffic();
    if(!sendSize)return;
    const size={...viewState(),tab:activeTab,height,dialogHeight};
    const stamp=JSON.stringify(size);
    if(stamp!==lastSize){lastSize=stamp;sendSize(size)}
  }
  function schedule(){if(!frame)frame=requestAnimationFrame(measure)}
  function init(){
    // Chromium can leave :focus-visible set after a native select popup closes.
    // Keep real focus and the caret, and show rings for keyboard navigation.
    const root=document.documentElement;
    document.addEventListener('pointerdown',()=>root.classList.add('pointer'),true);
    document.addEventListener('keydown',e=>{
      if(!['Shift','Control','Alt','Meta'].includes(e.key))root.classList.remove('pointer');
      if(!['PageUp','PageDown'].includes(e.key))return;
      const bar=dialog.open?$('dialogPages'):$('trafficPages');
      if(bar.offsetWidth&&(dialog.open||$('aircraft').contains(e.target))){
        e.preventDefault();
        (e.key==='PageUp'?bar.firstChild:bar.lastChild).click();
      }
    },true);
    for(const [name,button] of Object.entries(choices))button.onclick=()=>choose(name);
    $('toggleList').onclick=()=>showList($('toggleList').getAttribute('aria-expanded')!=='true');
    $('traffic').addEventListener('click',e=>{
      if(layout==='narrow'&&e.target.closest('.target-row[aria-disabled=false]'))showList(false);
    },true);
    for(const control of [$('sort'),document.querySelector('.filters')])
      control.addEventListener('click',()=>{listPage=0;schedule()});
    Array.from($('settingsNav').children).forEach((el,i)=>el.onclick=()=>settings(i));
    pager('trafficPages',delta=>{listPage+=delta;paginateTraffic()});
    pager('dialogPages',delta=>{
      if($('body').contains(document.activeElement))$('close').focus({preventScroll:true});
      dialogPage+=delta;measure();
    });
    $('moreFollowers').onclick=()=>show('Following you',Array.from($('followers').querySelectorAll('b'),person=>
      '<div class="pair"><span data-verbatim>'+safe(person.firstChild.textContent)+'</span><b>'+safe(person.querySelector('em').textContent)+'</b></div>').join(''));
    const resize=new ResizeObserver(schedule);
    for(const el of [app,traffic,$('followers'),$('body')])resize.observe(el);
    const changes=new MutationObserver(schedule);
    changes.observe(traffic,{childList:true});
    changes.observe($('followers'),{childList:true,attributes:true,attributeFilter:['hidden']});
    changes.observe($('body'),{childList:true,subtree:true});
    changes.observe(dialog,{attributes:true,attributeFilter:['open'],subtree:true});
    window.addEventListener('resize',schedule);
    choose('full');
  }
  return {init,choose,settings,connect:callback=>sendSize=callback,newDialog:()=>{dialogPage=0;schedule()},
    refresh:height=>{if(height&&height!==workHeight){workHeight=height;settings(activeTab)}}};
})();
function restoreView(view){
  if(!view)return;
  advanced(!!view.expanded);
  $('columns').classList.toggle('no-list',!!view.listHidden);
  WindowView.choose(view.compact?'compact':view.narrow?'narrow':'full');
  WindowView.settings(view.tab??0);
}
function viewState(){
  return {compact:$('app').classList.contains('compact'),narrow:$('app').classList.contains('narrow'),
    expanded:!$('advanced').hidden,listHidden:$('columns').classList.contains('no-list')};
}
