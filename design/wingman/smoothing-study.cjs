// Synthetic straight-line speed noise and lag in a coordinated turn.
// These are separate tests of the least-squares slope used in TargetEstimator.
// No filtering, position rejection, age projection or relay speed blend here.
const {sampleWindow}=require('./formation');
let seed=2701;
function random() { seed=(Math.imul(seed,1664525)+1013904223)>>>0;return seed/2**32 }
const speed=250*1852/3600;
const pointError=.5; // uniform noise, metres on the along-track axis
const data=Array.from({length:6000},(_,i)=>speed*i/10+(random()*2-1)*pointError);
const times=Array.from({length:30},(_,i)=>i/10);
for(const distance of [.3,1,5,15]){
  const {count,span}=sampleWindow(distance,times);
  let squares=0;
  for(let i=12;i<data.length;i++){
    let numerator=0,denominator=0;
    for(let j=0;j<count;j++){
      const delta=((count-1)/2-j)/10;
      numerator+=delta*data[i-j];denominator+=delta*delta;
    }
    squares+=((numerator/denominator-speed)*3600/1852)**2;
  }
  // With uniform time steps and constant turn rate, the fitted track points
  // along the tangent at the midpoint. This is course lag, not position lag.
  const turnRate=2;
  const turnSpan=sampleWindow(distance,times,null,undefined,true).span;
  console.log({distance,count,span:span.toFixed(1),rmsKnots:Math.sqrt(squares/(data.length-12)).toFixed(2),
    courseLagDegrees:(span*turnRate/2).toFixed(2),shortenedLagDegrees:(turnSpan*turnRate/2).toFixed(2)});
}
