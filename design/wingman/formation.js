// Read-only instruments. The frame moves with the lead.
// f = forward along the lead's true track, r = right, z = up. Units ft and s.
const Formation = (() => {
  const nm = 1852 / .3048;
  const kt = nm / 3600;
  const rad = Math.PI / 180;
  const clamp = (x,lo,hi) => Math.min(hi,Math.max(lo,x));
  const offset = step => Math.sign(step) * (Math.abs(step) <= 50 ? Math.abs(step)*10 : 500+(Math.abs(step)-50)*50);
  const step = ft => Math.sign(ft) * Math.round(Math.abs(ft) <= 500 ? Math.abs(ft)/10 : 50+(Math.abs(ft)-500)/50);
  const duration = seconds => {
    if (!Number.isFinite(seconds) || seconds<0 || seconds>=86400-.5) return '—';
    const t=Math.round(seconds), pad=x=>String(x).padStart(2,'0');
    return (t>=3600 ? pad(Math.floor(t/3600))+':' : '') + pad(Math.floor(t/60)%60)+':'+pad(t%60);
  };
  function sampleWindow(distance, times, manual, previousBand, turning) {
    // Use observed source times, not an assumed network update frequency.
    // 10% hysteresis either side of a boundary, and shorten a straight leg during turns.
    const edges=[.5,2,10];
    let band=previousBand ?? edges.filter(e=>distance>e).length;
    while(band<3 && distance>edges[band]*1.1) band++;
    while(band>0 && distance<edges[band-1]*.9) band--;
    const requested=manual ?? [3,5,8,12][band];
    const end=times.at(-1), minDurationCount=3;
    let count=Math.min(times.length,requested,turning?5:30);
    if (!manual) while(count>minDurationCount && end-times[times.length-count]>1.10001) count--;
    return {band,count,requested,span:count ? end-times[times.length-count] : 0};
  }
  // The fast position window and the independent ground speed cross-check
  // have different jobs. A short position history amplifies timing jitter.
  function speedCheck(points,reported,turning=false) {
    const times=points.map(p=>p.t);
    const window=sampleWindow(15,times,null,undefined,turning);
    const recent=points.slice(-window.count);
    const missing={...window,derived:null,gs:null,source:'Waiting for motion'};
    if(recent.length<3 || window.span<.15 || recent.some((p,i)=>
      ![p.t,p.n,p.e].every(Number.isFinite) || i>0 &&
      (p.t<=recent[i-1].t || p.t-recent[i-1].t>2 ||
        p.n===recent[i-1].n && p.e===recent[i-1].e)))return missing;
    const mean=recent.reduce((sum,p)=>sum+p.t,0)/recent.length;
    let nn=0,ee=0,tt=0;
    for (const p of recent) {
      const dt=p.t-mean;
      nn+=dt*(p.n-recent[0].n);ee+=dt*(p.e-recent[0].e);tt+=dt*dt;
    }
    const derived=Math.hypot(nn,ee)/tt/kt;
    if(!(derived>40 && derived<=1500))return missing;
    if(reported==null)return {...window,derived,gs:derived,source:'Position estimate'};
    if(!(reported>40 && reported<=1500) || Math.abs(derived-reported)>Math.max(15,reported*.05))
      return {...missing,derived,source:'Lead speed mismatch'};
    return {...window,derived,gs:reported,source:'WingMan GS'};
  }
  function geometry(s,settings) {
    const {f,r,z,vf,vr,vs,leadVs}=s;
    const distance=Math.hypot(f,r);
    const df=(s.routeSlot?.[0]??-settings.behind*nm)-f, dr=(s.routeSlot?.[1]??settings.right)-r, dz=settings.height-z;
    const error=Math.hypot(df,dr);
    const closing=distance>1 ? -(f*vf+r*vr)/distance : 0;
    // The slot travels along the old leg. Range and the trend arrow still use the live lead.
    const along=s.slotAngle==null?vf:vf+s.gs*kt*(1-Math.cos(s.slotAngle));
    const cross=s.slotAngle==null?vr:vr-s.gs*kt*Math.sin(s.slotAngle);
    const toSlot=error>1 ? (df*along+dr*cross)/error : 0;
    const horizontal=error<=30 ? 0 : toSlot>=2 ? error/toSlot : null;
    const measured=(vs-leadVs)*Math.sign(dz);
    const auto=settings.autoVs && settings.altitude && (s.rate??1)===1;
    const vsCap=Math.min(settings.maxVs, s.climbCap ?? Infinity);
    // GuidanceController uses lead V/S plus a correction in the direction of the slot.
    // Use measured convergence while established. A newly reversed demand is a plan.
    const commanded=clamp(leadVs+Math.sign(dz)*Math.max(100,Math.abs(dz)*2.5),-settings.maxVs,vsCap);
    const projected=(commanded-leadVs)*Math.sign(dz);
    const planned=auto && measured<50 && projected>=50 && Math.abs(dz)>15;
    const rate=auto ? planned ? projected : Math.min(measured,Math.sign(dz)>0 ? vsCap-leadVs : settings.maxVs+leadVs) : measured;
    const vertical=Math.abs(dz)<=15 ? 0 : rate>=50 ? Math.abs(dz)*60/rate : null;
    // Closest horizontal pass if both aircraft keep their current motion.
    // Project on the relative velocity, not on the line to the square.
    const miss=horizontal>0 ? Math.abs(df*cross-dr*along)/Math.hypot(along,cross) : 0;
    let reason='';
    if (s.lost) reason='Waiting for data';
    else if(s.paused)reason='Simulation paused';
    else if(s.routePending)reason='Route not started';
    else if(s.routeBuilding)reason='Recording route';
    else if(s.speedIssue)reason='Lead speed mismatch';
    else if(s.unknown)reason='Waiting for track';
    else if(s.unavailable)reason='Altitude limit';
    else if (s.orbit) reason='In orbit';
    else if (s.ahead) reason='Ahead hold';
    else if (s.turning) reason='Lead turning';
    else if (horizontal===null) reason=toSlot<0 ? 'Leaving slot' : 'Gap not closing';
    else if (miss>Math.max(100,error*.30)) reason='Not lined up yet';
    else if (vertical===null) reason=s.climbCap===0 ? 'Climb paused' : 'Height not closing';
    else if (!horizontal && !vertical && (Math.hypot(along,cross)>=2 || Math.abs(vs-leadVs)>100)) reason='Passing through';
    const seconds=reason ? null : Math.max(horizontal,vertical);
    if (!reason && duration(seconds)==='—') reason='Over 24 hours';
    return {df,dr,dz,distance,error,closing,toSlot,miss,horizontal,vertical,seconds,reason,planned,rate,
      inPlace:seconds===0,track:s.ownTrack??(s.track+Math.atan2(vr,s.gs*kt+vf)/rad+360)%360,
      gs:s.ownGs??Math.hypot(s.gs*kt+vf,vr)/kt,after:Math.hypot(f+10*vf,r+10*vr)};
  }
  // Current range rate needs no route or slot. The ten-second forecast
  // requires more confidence and is independent of flight control.
  function rangeTrend(s,g) {
    const unavailable=(label,tip)=>({label,tip,forecast:false,measured:false});
    if(s.paused)return unavailable('Simulation paused','The simulation is paused. There is no live movement.');
    if(s.ground)return unavailable('On ground','The distance forecast starts in flight.');
    if(s.orbit)return unavailable('Clockwise orbit','The circle shows the orbit radius.');
    if(!g||s.lost)return unavailable('Gap change —','Waiting for fresh positions from both aircraft.');
    if(s.speedIssue)return unavailable('Gap change —','The two speed readings for the lead disagree. Your own speed can differ.');
    if(s.unknown||!Number.isFinite(g.closing)||Math.hypot(s.vf,s.vr)>=750*kt)
      return unavailable('Gap change —','Waiting for reliable speeds and directions.');
    if(Math.abs(g.closing)<2)return unavailable('Steady range','The gap changes by less than 2 ft per second.');
    let tip='';
    if(s.turning)tip='The lead is turning. The 10-second forecast returns on a steady course.';
    else if(s.routePending)tip='The route has not started. The number shows how fast the gap changes now.';
    else if(s.routeBuilding)tip='WingMan is recording the route. The number shows how fast the gap changes now.';
    else if(s.ahead)tip='You are ahead of your position. The number shows how fast the gap changes now.';
    else if(s.rate!=null&&s.rate!==1)tip='The 10-second forecast needs normal simulation speed (1×).';
    else if(s.unavailable)tip='The selected height is out of reach. Only the current range rate is shown.';
    return {measured:true,forecast:!tip,tip:tip||'The arrow shows how much the gap may change in 10 seconds.'};
  }
  // Hide unreliable measurements immediately. One good frame cannot make a
  // missing value blink back on. A deliberate setting change resets the gate.
  class ReadingGate {
    ready(valid,key,now) {
      if(key!==this.key||now<this.last||now-this.last>=2)this.missing=false;
      this.last=now;this.key=key;
      if(!valid){this.missing=true;this.since=null;return false}
      if(this.missing){
        this.since??=now;
        if(now-this.since<1)return false;
        this.missing=false;
      }
      return true;
    }
  }
  function orbitRadius(tas,wind) {
    return ((tas+wind)*1852/3600)**2/(9.80665*Math.tan(20*rad))/1852;
  }
  // Same pressure conversion used by the app. Preview uses one fixed example atmosphere.
  function cas(mach,pressure) {
    const impact=pressure*((1+.2*mach*mach)**3.5-1);
    return 340.294/(1852/3600)*Math.sqrt(5*((impact/101325+1)**(2/7)-1));
  }
  class EtaClock {
    read(value,key,now,smooth=true) {
      const dt=now-this.at;
      if(smooth && key===this.key && dt>=0 && dt<2 && value>0 && this.value>0){
        const remaining=Math.max(0,this.value-dt);
        if(Math.abs(value-remaining)<Math.max(15,value*.5))
          value=remaining+(value-remaining)*(1-Math.exp(-dt/2));
      }
      this.value=value;this.key=key;this.at=now;
      return value;
    }
  }
  function catchUp(s,g,settings,agl) {
    if(!g||s.turning||s.ground||s.orbit||s.ahead||s.routeBuilding||s.routeSlot||s.paused||s.unknown||
      s.speedIssue||s.unavailable||s.climbCap===0||!(agl>=10000)||!(s.agl>=10000)||!(g.gs>80&&s.gs>80)||
      Math.abs(s.vs)>300||Math.abs(s.leadVs)>300||Math.abs(g.dz)>300||
      Math.cos((s.track-g.track)*rad)<.9994||Math.abs(g.dr)>nm*.2)return [];
    return [2,4].flatMap(rate=>{
      const gap=g.df/nm;
      const closure=rate*g.gs*Math.cos((s.track-g.track)*rad)-s.gs;
      const until=(gap-5)*3600/closure;
      const drift=rate*g.gs*Math.sin((g.track-s.track)*rad)*until/3600;
      return gap>=(rate===4?30:10)&&closure>5&&until>=45&&until<86400&&Math.abs(drift-g.dr/nm)<.5
        ? [{rate,until}]:[];
    });
  }
  function mapScale(s,g,p,forecast) {
    // At a stand the airborne slot can be miles away and would hide both aircraft.
    const fit=s.apron ? Math.max(50,g.distance) :
      Math.max(100,g.distance,s.orbit?s.radius*nm:Math.hypot(p.behind*nm,p.right),forecast?g.after:0);
    return [.025,.05,.1,.15,.2,.25,.3,.4,.5,.75,1,1.5,2,2.5,3,4,5,7.5,10,15,20,30,40,50,75,100,150].find(m=>m*nm>=fit*1.14) || 150;
  }
  return {nm,kt,rad,clamp,step,offset,duration,sampleWindow,speedCheck,geometry,rangeTrend,mapScale,orbitRadius,cas,EtaClock,ReadingGate,catchUp};
})();
if (typeof module !== 'undefined') module.exports=Formation;
