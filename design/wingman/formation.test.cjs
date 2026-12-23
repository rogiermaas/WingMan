const {test}=require('node:test');
const assert=require('node:assert/strict');
const {offset,step,kt,nm,geometry,duration,sampleWindow,speedCheck,orbitRadius,cas}=require('./formation');
const lead={f:-.32*nm,r:-.06*nm,z:-120,vf:30,vr:8,gs:285,vs:650,leadVs:350,track:32};
const slot={behind:.1,right:0,height:0,altitude:true,autoVs:true,maxVs:1500};
const calc=(s,p)=>geometry({...lead,...s},{...slot,...p});
test('Current range rate and the 10-second forecast have independent validity',()=>{
  const {rangeTrend}=require('./formation');
  assert.equal(rangeTrend(lead,calc()).forecast,true);
  for(const flag of ['turning','routeBuilding','routePending','ahead','unavailable']){
    const trend=rangeTrend({...lead,[flag]:true},calc({[flag]:true}));
    assert.ok(trend.measured&&!trend.forecast);
    assert.ok(trend.tip.length>10);
  }
  assert.equal(calc({routePending:true,routeBuilding:true}).reason,'Route not started');
  for(const flag of ['lost','speedIssue','unknown']){
    const trend=rangeTrend({...lead,[flag]:true},calc({[flag]:true}));
    assert.ok(!trend.measured&&!trend.forecast);
    assert.equal(trend.label,'Gap change —');
  }
  assert.match(rangeTrend({...lead,speedIssue:true},calc()).tip,/two speed readings/);
  assert.match(rangeTrend(lead,null).tip,/positions/);
});
test('A bad reading blanks immediately, brief recoveries stay quiet and new settings reset the timer',()=>{
  const gate=new (require('./formation').ReadingGate)();
  assert.equal(gate.ready(true,'a',1),true);
  assert.equal(gate.ready(false,'a',1.1),false);
  for(const [t,valid] of [[1.3,true],[1.8,true],[2,false],[2.25,true],[3,true]])assert.equal(gate.ready(valid,'a',t),false);
  assert.equal(gate.ready(true,'a',3.25),true);
  assert.equal(gate.ready(false,'a',3.5),false);
  assert.equal(gate.ready(true,'b',3.6),true);
});
test('A faster follower is normal and a real lead mismatch pauses only the ETA',()=>{
  assert.ok(calc({vf:65*kt}).reason!=='Lead speed mismatch');
  const conflict=calc({speedIssue:'Lead speed mismatch'});
  assert.equal(conflict.reason,'Lead speed mismatch');
  assert.equal(conflict.seconds,null);
  assert.equal(calc({speedIssue:true,routeBuilding:true}).reason,'Recording route');
});
test('Both clocks and small height changes',()=>{
  const base=calc(),up=calc({}, {height:500}),nudge=calc({}, {height:10});
  assert.equal(duration(base.seconds),'00:45');assert.equal(duration(up.seconds),'02:04');
  assert.equal(base.horizontal,up.horizontal);assert.equal(base.vertical,24);assert.equal(nudge.vertical,26);
  assert.equal(nudge.seconds,base.seconds);assert.equal(up.vertical,up.seconds);
  assert.equal(duration(3694),'01:01:34');
  for(const time of [null,NaN,Infinity,-5,86400])assert.equal(duration(time),'—');
});
test('Vertical closure relative to climbing or descending lead and authority',()=>{
  assert.equal(calc({vs:1000,leadVs:500}).vertical,14.4);
  assert.equal(calc({vs:1000,leadVs:500},{maxVs:600}).vertical,72);
  assert.equal(calc({vs:1000,leadVs:650},{maxVs:600}).seconds,null);
  assert.equal(calc({vs:0,leadVs:0,climbCap:0}).seconds,null);
  assert.equal(calc({vs:-500,leadVs:-100,z:200}).vertical,30);
  assert.equal(calc({vs:0,leadVs:0},{autoVs:false}).seconds,null);
  assert.equal(calc({vs:0,leadVs:0},{altitude:false}).seconds,null);
  assert.ok(calc({vs:0,leadVs:0}).planned);
});
test('Lead range and closure to selected slot are different',()=>{
  const x=calc({}, {behind:.6});
  assert.ok(x.closing>0);assert.ok(x.toSlot<0);assert.equal(x.seconds,null);
  const miss=calc({r:0,vf:5,vr:40});assert.equal(miss.reason,'Not lined up yet');
  assert.ok(miss.miss<miss.error && miss.miss>miss.error*.98);
  assert.equal(calc({vf:1,vr:0}).seconds,null);
  assert.equal(calc({f:-.1*nm,r:0,vf:0,vr:0,z:0,vs:350}).seconds,0);
  assert.equal(calc({f:-.1*nm,r:0,z:0}).reason,'Passing through');
  for(const flag of ['turning','lost','orbit','ahead'])assert.equal(calc({[flag]:true}).seconds,null);
});
test('Slider increments, both directions, symmetric at 0',()=>{
  assert.equal(offset(0),0);assert.equal(offset(50),500);assert.equal(offset(-51),-550);
  assert.equal(offset(80),2000);
  for(let i=-80;i<=80;i++)assert.equal(step(offset(i)),i);
});
const times=hz=>Array.from({length:30},(_,i)=>i/hz);
test('Distance bands with hysteresis and sampling by timestamp',()=>{
  for(const [d,n] of [[.5,3],[.501,5],[2,5],[2.1,8],[10,8],[10.01,12]]){
    assert.equal(sampleWindow(d,times(10)).count,n);
  }
  assert.equal(sampleWindow(2.1,times(10),null,1).count,5);
  assert.equal(sampleWindow(1.9,times(10),null,2).count,8);
  assert.equal(sampleWindow(1.79,times(10),null,2).count,5);
  assert.equal(sampleWindow(20,times(10),null,0,true).count,5);
  assert.equal(sampleWindow(20,times(5)).count,6);
  assert.equal(sampleWindow(20,times(1)).count,3);
  assert.equal(sampleWindow(20,times(1),15).count,15);
  assert.equal(sampleWindow(20,[0,.1,.2,.9,1,1.1,1.21]).count,5);
  assert.equal(sampleWindow(20,[0,.1]).count,2);
});
test('Faster or windier orbits widen. Mach-to-IAS depends on pressure.',()=>{
  assert.ok(orbitRadius(240,10)>orbitRadius(210,10));
  assert.ok(orbitRadius(240,10)<orbitRadius(240,20));
  assert.ok(cas(.78,70000)>cas(.78,40000));
  assert.ok(Math.abs(kt*3600-nm)<1e-6);
});
test('Speed uses a second history and refuses stale or contradictory motion',()=>{
  const history=times(10).map(t=>({t,n:0,e:t*kt*250}));
  assert.equal(speedCheck(history,252).gs,252);
  assert.equal(speedCheck(history,252).count,12);
  assert.equal(speedCheck(history,252,true).count,5);
  assert.ok(Math.abs(speedCheck(history,null).gs-250)<.001);
  assert.equal(speedCheck(history,290).gs,null);
  assert.equal(speedCheck(history.slice(0,2),250).gs,null);
  assert.equal(speedCheck([...history,{...history.at(-1),t:3}],250).gs,null);
  assert.equal(speedCheck([...history,{t:7,n:0,e:500}],250).gs,null);
  assert.equal(speedCheck([...history,{t:2.9,n:2,e:3}],250).gs,null);
});

test('ETA smooths measurements but resets on input, gaps and missing data',()=>{
  const {EtaClock}=require('./formation');
  const clock=new EtaClock();
  assert.equal(clock.read(70,'a',1),70);
  const changing=clock.read(75,'a',1.25);
  assert.ok(changing>69.75&&changing<71);
  assert.equal(clock.read(100,'b',1.26),100);
  assert.equal(clock.read(null,'b',1.27),null);
  assert.equal(clock.read(101,'b',1.28),101);
  assert.equal(clock.read(96,'b',7),96);
});
test('Path, closure and route use distinct reasons and an actual trail slot',()=>{
  assert.equal(calc({vf:0,vr:0}).reason,'Gap not closing');
  assert.equal(calc({vr:48}).reason,'Not lined up yet');
  assert.equal(calc({routeBuilding:true}).reason,'Recording route');
  assert.equal(calc({paused:true}).seconds,null);
  assert.equal(calc({routeSlot:[-1000,30]}).df,-1000-lead.f);
});
test('Manual 2x and 4x estimates are real times to the 5 NM margin',()=>{
  const {catchUp}=require('./formation');
  const s={...lead,track:0,ownTrack:0,ownGs:300,gs:250,agl:14500,f:-40.1*nm,r:0,z:0,vr:0,vs:0,leadVs:0};
  const advise=x=>catchUp({...s,...x},calc({...s,...x}),slot,14300);
  const choices=advise({});
  assert.equal(choices.length,2);
  assert.equal(Math.round(choices[0].until),360);
  assert.equal(Math.round(choices[1].until),133);
  for(const x of [{turning:true},{paused:true},{agl:1000},{vs:800},{ownTrack:45},{routeSlot:[-40,5]},{f:-2*nm}])
    assert.deepEqual(advise(x),[]);
});

test('Parked aircraft stay separate at OMDB even with five miles of airborne spacing',()=>{
  const {mapScale}=require('./formation');
  const g={distance:80.23/.3048,after:9000},p={behind:5,right:2000};
  assert.equal(mapScale({apron:true},g,p,true),.05);
  assert.equal(mapScale({},g,p,false),7.5);
  assert.equal(mapScale({apron:true},{distance:.14*nm},p,false),.2);
});
