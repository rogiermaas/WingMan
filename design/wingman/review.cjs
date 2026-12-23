const fs = require('node:fs/promises');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { pathToFileURL } = require('node:url');
const assert = require('node:assert/strict');

async function retry(fn) {
    for (let i = 0; i < 80; i++) {
        try { const result = await fn(); if (result) return result; } catch {}
        await new Promise(resolve => setTimeout(resolve, 125));
    }
    throw new Error('Timed out waiting for Edge');
}

async function main() {
    const width=970, height=800, verify=!process.argv.includes('--screenshots-only');
    const root=await fs.realpath('artifacts');
    const profile = await fs.mkdtemp(path.join(root,'wingman-preview-test-'));
    const edge = spawn(String.raw`C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe`, [
        '--headless=new', '--window-position=-2460,304', '--disable-gpu', '--no-first-run', '--disable-extensions', '--hide-scrollbars',
        '--remote-debugging-port=0', '--user-data-dir=' + profile, 'about:blank'
    ], {windowsHide: true, stdio: 'ignore'});
    let socket;
    try {
        const [port] = await retry(async () => (await fs.readFile(path.join(profile, 'DevToolsActivePort'), 'utf8')).split(/\r?\n/));
        const target = await retry(async () => {
            const list = await (await fetch('http://127.0.0.1:' + port + '/json/list')).json();
            return list.find(item => item.type === 'page');
        });
        socket = new WebSocket(target.webSocketDebuggerUrl);
        await new Promise((resolve, reject) => {
            socket.addEventListener('open', resolve, {once:true});
            socket.addEventListener('error', reject, {once:true});
        });
        let next = 0;
        const pending = new Map();
        socket.addEventListener('message', event => {
            const message = JSON.parse(event.data), job = pending.get(message.id);
            if (!job) return;
            pending.delete(message.id);
            if (message.error) job.reject(new Error(message.error.message));
            else job.resolve(message.result);
        });
        function call(method, params = {}) {
            const id = ++next;
            return new Promise((resolve,reject) => {
                pending.set(id,{resolve,reject});
                socket.send(JSON.stringify({id,method,params}));
            });
        }
        async function evaluate(expression) {
            const answer=await call('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true}); if(answer.exceptionDetails)throw new Error(JSON.stringify(answer.exceptionDetails)); return answer.result.value;
        }
        await call('Page.enable');
        await call('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
        const errors=[]; socket.addEventListener('message',e=>{const msg=JSON.parse(e.data);if(msg.method==='Runtime.exceptionThrown') errors.push(msg.params.exceptionDetails.exception?.description)}); await call('Runtime.enable');
        await call('Page.navigate',{url:pathToFileURL(path.resolve('artifacts/WingMan-layout-preview.html')).href});
        await retry(() => evaluate("document.readyState === 'complete' && !!document.querySelector('#more')"));
        async function capture(name,w=970,h=780){
            await call('Emulation.setDeviceMetricsOverride',{width:w,height:h,deviceScaleFactor:1,mobile:false});
            await evaluate('new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(()=>r(true))))');
            const dims=await evaluate(`(() => {
                const els=[...document.querySelectorAll('main, .setting, .target-row, .readout, .stats, .axes, .actions, .adjust, .instrument, .setting>div, #phase, #why, .system, .detail, .filters, .filters button, .legend, #followers, #advanced, #mini, .sharebar, .position span, header, .side, .scope, .breakdown, #aircraft')];
                return {height:document.body.scrollHeight,width:document.documentElement.scrollWidth,
                 overflow:els.filter(el=>el.offsetWidth && el.scrollWidth>el.clientWidth+1).map(el=>(el.id||el.className)+': '+el.scrollWidth+' / '+el.clientWidth),
                 alignment:[...document.querySelectorAll('.setting')].filter(el=>el.offsetWidth).map(el=>[...el.children].map(c=>{const r=c.getBoundingClientRect();return r.top+r.height/2})),
                 eta:$('eta').textContent};
            })()`);
            const {data} = await call('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip:{x:0,y:0,width:w,height:dims.height,scale:1}});
            await fs.writeFile(path.resolve('artifacts/WingMan-layout-preview'+(name?'-'+name:'')+'.png'),Buffer.from(data,'base64'));
            console.log(name||'main',w,dims.height,'ETA',dims.eta,dims.overflow);
            if(verify){
                assert.ok(dims.width<=w,'page clipped');
                assert.deepEqual(dims.overflow,[]);
                assert.ok(dims.alignment.every(([a,b])=>Math.abs(a-b)<1.1),'row not centered');
            }
        }
        assert.deepEqual(errors,[]);
        const run=expression=>evaluate('(()=>{'+expression+';return true})()');
        const click=id=>run("$('"+id+"').click()");
        const input=(id,value)=>run("var el=$('"+id+"');el.value='"+value+"';el.dispatchEvent(new Event('input'));el.dispatchEvent(new Event('change'))");
        async function checkPin(theme,compact){
            await call('Emulation.setDeviceMetricsOverride',{width:compact?542:970,height:compact?260:660,deviceScaleFactor:1,mobile:false});
            if(compact)await click('compact');
            const state=()=>evaluate(`(()=>{
                const button=$('pin'),icon=getComputedStyle(button.querySelector('svg'));
                return {pressed:button.getAttribute('aria-pressed'),tilted:icon.transform!=='none',
                  filled:icon.fill===icon.color,width:button.offsetWidth};
            })()`);
            const off=await state();
            assert.ok(off.pressed==='false'&&off.tilted&&!off.filled);
            await click('pin');
            assert.deepEqual(await state(),{pressed:'true',tilted:false,filled:true,width:off.width});
            await capture('pinned-'+theme+(compact?'-compact':''),compact?542:970,compact?260:660);
            await click('pin');
            assert.deepEqual(await state(),off);
            if(compact)await click('fullView');
        }
        await input('theme','light');await capture('',970,602);
        await checkPin('light',false);await checkPin('light',true);
        await input('theme','dark');await capture('dark',970,602);
        await checkPin('dark',false);await checkPin('dark',true);
        await click('more');await capture('expanded',970,795);
        await click('readHelp');assert.match(await evaluate("$('body').textContent"),/You fly.*250 knots.*270°/);await capture('read-only',970,850);await click('close');
        const snapshot=()=>evaluate("JSON.stringify([$('target-name').textContent,$('side').value,$('height').value,$('behind').value,$('theme').value,mode])");
        async function checkLatency(code,view){
            const positions=await evaluate(`(()=>{
                const delay=$('relay').querySelector('span'),initial=delay.textContent;
                const readings=['','0 ms','9 ms','24 ms','123 ms','1000 ms','9999 ms'].map(value=>{
                    delay.textContent=value;
                    return ['apMode','vsMode','simRate','help','version'].map(id=>{
                        const {x,y}=$(id).getBoundingClientRect();
                        return [x,y];
                    });
                });
                delay.textContent=initial;
                return readings;
            })()`);
            for(const position of positions)assert.deepEqual(position,positions[0],code+' '+view+' footer moves with latency');
        }
        const beforeLanguage=await snapshot();
        const languageFile=await fs.readFile(path.join(__dirname,'languages.js'),'utf8');
        const catalogue=languageFile.split('function catalogue(){return \x60')[1].split('\x60}')[0].trim().split(/\r?\n/).map(line=>line.split('|'));
        const hintSource=await fs.readFile(path.join(__dirname,'hints.js'),'utf8');
        const topics=JSON.parse('{'+hintSource.split('const topics={')[1].split('};')[0].replace(/^(\s*)(\w+):/gm,'$1"$2":')+'}');
        const labels=new Set(catalogue.map(row=>row[0]));
        for(const [name,tip] of Object.values(topics)){
            assert.ok(labels.has(tip),tip);
            assert.ok(labels.has(name)||['IAS / Mach','SimConnect'].includes(name),name);
        }
        console.log('Checking '+catalogue.length+' translations and '+Object.keys(topics).length+' help topics per language');
        assert.equal(await evaluate('document.documentElement.lang'),'en');
        for(const [code,label,hint] of [['nl','Volgen','Je vliegt zelf'],['de','Folgen','Du fliegst selbst'],['fr','Suivre','Vous pilotez'],['en','Follow user','You fly']]){
            await click('language');
            if(code==='nl')await capture('languages',970,870);
            await run("document.querySelector('[data-lang="+code+"]').click()");
            assert.equal(await evaluate('document.documentElement.lang'),code);
            assert.equal(await evaluate("$('follow').textContent.trim()"),label);
            assert.equal(await evaluate("localStorage.getItem('WingMan.preview.language')"),code);
            const versionMark=await evaluate(`(()=>{
              const row=document.querySelector('.target-row'),copy=row.cloneNode(true);
              row.after(copy);
              try {
                const s={name:'A very long pilot name that would normally overflow',star:true,appOnly:true,
                  wingMan:true,olderVersion:'1.1.9',distance:'',model:'',status:'WingMan'};
                paintContact(copy,s);
                const warning=copy.querySelector('.olderClient i'),name=copy.querySelector('.olderClient');
                const visible=warning.querySelector('svg').getBoundingClientRect().width===12&&warning.getBoundingClientRect().right<=name.getBoundingClientRect().right+1;
                const hint=warning.getAttribute('aria-label');
                paintContact(copy,{...s,distance:'1.0 NM'});
                if(warning.title!==hint||copy.querySelector('.olderClient i')!==warning)throw Error('Missing or unstable version tooltip');
                paintContact(copy,{...s,olderVersion:null});
                const cleared=!copy.querySelector('.olderClient')&&!name.title;
                paintContact(copy,{...s,wingMan:false});
                return [visible,hint,cleared,!copy.querySelector('.olderClient')];
              } finally {copy.remove()}
            })()`);
            assert.deepEqual(versionMark,[true,await evaluate("Languages.translate('This pilot has not updated yet and is using an older version of WingMan.')+' (v1.1.9)'"),true,true]);
            if(code==='nl'){
                await run("paintContact(document.querySelector('.target-row'),{name:'Pilot 2',star:true,wingMan:true,olderVersion:'1.1.16',track:32,model:'Fenix A321',distance:'1.2 NM',status:'WingMan'})");
                await capture('older-client-nl',920,890);
                await run("drawList()");
            }
            await run(`(()=>{
              const previous=live;
              try {
                live={rows:[],samples:0,routeLength:0,drawnGround:0,gsx:{state:'noSim',models:false,linked:false}};
                GroundView.showChecks();
              } finally { live=previous; }
            })()`);
            assert.ok(await evaluate("$('gsxAdvice').textContent.includes('GSX Pro')"));
            assert.equal(await evaluate("$('gsxAdvice').textContent.includes('For 3D vehicles')"),code==='en');
            await capture('gsx-'+code,870,650);
            assert.ok(await evaluate("$('dialog').scrollHeight<=$('dialog').clientHeight+1 && !$('gsxAdvice').hidden"));
            await run(`(()=>{
              const previous=live;
              try {
                live={drawnGround:2,gsx:{state:'ready',milliseconds:123,linked:true,models:true}};
                GroundView.diagnostics();
              } finally { live=previous; }
            })()`);
            assert.ok(await evaluate("$('gsxStatus').innerText.includes('123 ms') && $('gsxAdvice').hidden"));
            await click('close');
            await run("window.replies=[];window.pm=(id,running,ask=true,failed=[])=>showPmdgSetup({id,ask,running,models:['737-800 · MSFS 2024 (Steam)'],failed},(a,v)=>window.replies.push([a,v]))");
            await run("pm('"+code+"1',true)");
            const restart=await evaluate("Languages.translate('Finish your flight, then restart MSFS to use the new setting.')");
            assert.equal(await evaluate("$('pmdgAllow').textContent"),{en:'Enable sharing',nl:'Delen aanzetten',de:'Freigabe aktivieren',fr:'Activer le partage'}[code]);
            assert.ok((await evaluate("$('body').innerText")).includes(restart));
            assert.ok((await evaluate("$('body').innerText")).includes('EnableDataBroadcast=1'));
            assert.equal(await evaluate("document.activeElement.id==='pmdgAllow'"),false);
            assert.equal(await evaluate("[...document.querySelectorAll('#dialog,#body,#body button')].every(e=>e.clientWidth>=e.scrollWidth-1&&e.clientHeight>=e.scrollHeight-1)"),true);
            await capture('pmdg-'+code,970,870);
            await click('pmdgLater');
            await retry(()=>evaluate("window.replies.length===1"));
            await run("pm('"+code+"1',true)");
            assert.equal(await evaluate("$('dialog').open"),false);
            await run("pm('"+code+"2',false)");
            assert.equal((await evaluate("$('body').innerText")).includes(restart),false);
            await click('close');
            await retry(()=>evaluate("window.replies.length===2"));
            await run("pm('"+code+"3',false)");
            await click('pmdgAllow');
            await retry(()=>evaluate("window.replies.length===3"));
            await run("pm('"+code+"4',true,false,['737-600 · MSFS 2020 (Store)'])");
            assert.ok((await evaluate("$('body').innerText")).includes(restart));
            assert.equal(await evaluate("!!$('pmdgAllow')"),false);
            await click('pmdgDone');
            await retry(()=>evaluate("window.replies.length===4"));
            await run("pm('"+code+"5',true)");
            for(const type of ['keyDown','keyUp'])await call('Input.dispatchKeyEvent',{type,key:'Escape',code:'Escape',windowsVirtualKeyCode:27});
            await retry(()=>evaluate("window.replies.length===5"));
            assert.deepEqual(await evaluate('window.replies'),[false,false,true,false,false].map((allow,i)=>['pmdgSetup',{id:code+(i+1),allow}]));
            const notice=await evaluate("Languages.translate('17:03:52   MSFS   Connection lost. Retrying automatically.')");
            assert.ok(notice.startsWith('17:03:52   MSFS   '));
            assert.equal(notice.includes('Connection lost.'),code==='en');
            const column={en:0,nl:1,de:2,fr:3}[code];
            const cases=catalogue.map(row=>[row[0],row[column]].map(s=>s.replaceAll('{}','1943')));
            const misses=await evaluate(JSON.stringify(cases)+'.filter(([src,want])=>Languages.translate(src)!==want)');
            assert.deepEqual(misses,[],code+' catalogue and dynamic text');
            const readback=await evaluate(String.raw`Languages.translate('Aircraft selectors: M0.78 · HDG 127° · ALT 39000 ft · V/S —\nAutothrottle armed.')`);
            assert.equal(readback.split('\n')[1],{en:'Autothrottle armed.',nl:'A/T staat op ARM.',de:'A/T steht auf ARM.',fr:'A/T est sur ARM.'}[code]);
            const orbit=await evaluate("Languages.translate(\"Circling clockwise at 2.5 NM radius. Holding 800 ft above the lead's ground; follow resumes above 600 ft AGL. Right offset resumes when following.\")");
            assert.equal(/clockwise|above the lead|Right offset/.test(orbit),code==='en');
            assert.ok(['2.5','800','600'].every(v=>orbit.includes(v)));
            const speedView=await evaluate(`(()=>{
              const saved=[number('maxIas'),number('maxMach')];
              showSpeedLimits(false,253.724,.821);
              const check=$('poleIas').textContent==='253.7'&&$('poleMach').textContent==='0.821'&&$('maxIas').hidden&&$('maxMach').disabled;
              showSpeedLimits(false,null,null);
              const missing=$('poleIas').textContent==='—'&&$('poleMach').textContent==='—';
              showSpeedLimits(true,210,.67);
              const manual=$('poleIas').hidden&&!$('maxIas').disabled&&saved[0]===number('maxIas')&&saved[1]===number('maxMach');
              render();return [check,missing,manual];
            })()`);
            assert.deepEqual(speedView,[true,true,true]);
            await click('help');
            const helpBody=await evaluate("$('body').textContent");
            assert.ok(['SPD INTV','HDG SEL','VNAV','LNAV','V/S'].every(token=>helpBody.includes(token)));
            assert.equal(helpBody.includes('speed window blank'),code==='en');
            await click('close');
            assert.equal(await snapshot(),beforeLanguage);
            assert.equal(await evaluate("$('apMode').querySelector('b').textContent"),{en:'On',nl:'Aan',de:'Ein',fr:'Activé'}[code]);
            const tip=await evaluate("$('smoothingTip').textContent");
            assert.ok(tip.startsWith({en:'More position',nl:'Meer positie',de:'Mehr Positions',fr:'Plus de mesures'}[code]));
            assert.ok(await evaluate("[document.querySelector('label[for=smoothing]'),$('smoothing'),$('samples'),$('samplesInfo')].every(el=>el.title===$('smoothingTip').textContent)"));
            assert.ok(await evaluate("!document.querySelector('.detail') && document.querySelectorAll('#advanced .setting .infoButton').length===12"));
            // Exercise the real dialog without leaving mock traffic in the flight preview.
            await run(`(()=>{
                const previous=live;
                const ground={flags:65536+32768+1+2+16+256,stand:"Gate A12",speed:0,heading:28,
                    jets:[{x:-248,y:304,stage:7,door:1,local:"Free in MSFS"}],
                    objects:[{x:-230,y:75,h:10,kind:"Baggage carts"},{x:205,y:-32,h:80,kind:"Buses"},{x:100,y:170,h:230,kind:"Power units"}]};
                try {
                    live={rows:[{key:"test",name:"Pilot 2",ground}],selectedKey:"test",groundVisuals:true,options:{observeOnly:false},drawnGround:3};
                    GroundView.open();
                } finally { live=previous; }
            })()`);
            assert.equal(await evaluate("document.querySelectorAll('.rampMap g[transform]').length"),3);
            assert.ok(await evaluate("$('ramp').innerText.includes('Gate A12')"));
            assert.ok(await evaluate("$('ramp').innerText.includes(Languages.translate('Free in MSFS'))"));
            if(code==='nl')await capture('gsx-gate-nl',920,890);
            assert.ok(await evaluate("document.querySelector('.rampMap').clientHeight>=160"));
            assert.ok(await evaluate("$('dialog').scrollHeight<=$('dialog').clientHeight+1"));
            const cached=await evaluate(`(()=>{
                const row=document.createElement('button');
                row.innerHTML='<small></small><small></small>';
                const s={name:"Pilot 2",cached:true,distance:"0.49 NM",status:"Last known",ground:{held:true,speed:0,flags:128,stand:"Gate A12",jets:[],objects:[]}};
                GroundView.row(row,s);
                return [row.lastChild.textContent,GroundView.diagram(s).includes(row.lastChild.textContent)];
            })()`);
            assert.deepEqual(cached,[{en:'Last known',nl:'Laatst bekend',de:'Letzter Stand',fr:'Dernier état'}[code],true]);
            assert.deepEqual(await evaluate("GroundView.describe({speed:9,flags:0,stand:''})"),{place:"Taxiing",activities:[],stand:""});
            assert.equal(await evaluate("GroundView.describe({speed:1,flags:128,stand:''}).place"),"Pushback");
            await click('close');
            await click('devHelp');
            assert.ok((await evaluate("$('body').textContent")).includes(code==='fr'?'128 Mio':'128 MiB'));
            await click('close');
            const vs=await evaluate("yes('autoVs')");
            await click('autoVsHelp');
            assert.equal(await evaluate("$('body').textContent"),await evaluate("Languages.translate('Let WingMan adjust your climb or descent to reach the selected height.')"));
            assert.equal(await evaluate("yes('autoVs')"),vs);
            await click('close');await click('samplesInfo');
            assert.equal(await evaluate("$('dialogTitle').textContent"),await evaluate("Languages.translate('Position smoothing')"));
            const body=await evaluate("$('body').innerText");
            for(const line of ['Position · requested / used','Speed check','GS from positions','Speed source','WingMan GS']){
                const expected=await evaluate('Languages.translate('+JSON.stringify(line)+')');
                if(code!=='en')assert.notEqual(expected,line);
                assert.ok(body.includes(expected),code+' missing '+expected);
            }
            if(code==='nl'){
                assert.ok(body.includes('Grondsnelheid via WingMan'));
                assert.equal(await evaluate("Languages.translate('Commands stopped. Speed disagreement.')"),'Opdrachten gestopt. Snelheden wijken af.');
                assert.equal(await evaluate("Languages.translate('Help · Dev mode · auto-send')"),'Hulp · Dev-modus · auto-verzenden');
            }
            await capture('smoothing-'+code,922,890);
            assert.ok(await evaluate("[...document.querySelectorAll('#body .pair')].every(e=>e.clientHeight<35)"),code+' smoothing row wrapped');
            const buttons=await evaluate("['minimize','closeWindow'].map(id=>$(id).getAttribute('aria-label'))");
            assert.deepEqual(buttons,{en:['Minimize','Close WingMan'],nl:['Minimaliseren','WingMan sluiten'],de:['Minimieren','WingMan schließen'],fr:['Réduire','Fermer WingMan']}[code]);
            await click('close');await click('showTips');
            await input('side',1);await input('side',0);
            assert.equal(await evaluate("localStorage.getItem('WingMan.preview.showTips')"),'0');
            await run("Languages.select('de');Languages.select('"+code+"')");
            assert.ok(await evaluate("!document.querySelector('main [title],main svg title') && [...document.querySelectorAll('.infoButton')].every(el=>!el.getClientRects().length)"));
            if(code==='nl')await capture('no-tips-nl',922,850);
            await run("document.body.dispatchEvent(new KeyboardEvent('keydown',{key:'F1',bubbles:true}))");
            assert.ok(await evaluate("$('dialog').open && !!$('devDetails')"));
            await click('close');
            await click('showTips');
            assert.equal(await evaluate("$('samplesInfo').title"),tip);
            assert.equal(await evaluate("localStorage.getItem('WingMan.preview.showTips')"),'1');
            await call('Emulation.setDeviceMetricsOverride',{width:542,height:320,deviceScaleFactor:1,mobile:false});
            await run("restoreView({expanded:true,listHidden:true,compact:true,narrow:false})");
            await checkLatency(code,'compact');
            assert.deepEqual(await evaluate('viewState()'),{expanded:true,listHidden:true,compact:true,narrow:false});
            await run("restoreView({expanded:true,listHidden:false,compact:false})");
            await click('readHelp');
            assert.ok((await evaluate("$('body').textContent")).includes(hint));
            if(code==='nl')await capture('read-only-nl',970,870);
            await click('close');
            await capture(code,922,890);
            await run("$('trafficPages').lastChild.click()");
            const presence=await evaluate(`(()=>{
                const row=document.querySelector('[data-symbol=user]'),liveRow=document.querySelector('[data-index="0"]');
                const reference=liveRow;
                const visible=!reference.hidden;
                reference.hidden=false;
                const offset=(node,selector)=>node.querySelector(selector).getBoundingClientRect().top-node.getBoundingClientRect().top;
                const result={model:row.querySelector('small').textContent,range:row.querySelector('span:last-child b').textContent,
                  state:row.querySelector('span:last-child small').textContent,
                  aligned:['b','span:last-child small'].every(sel=>offset(row,sel)===offset(reference,sel))};
                reference.hidden=!visible;
                return result;
            })()`);
            assert.deepEqual(presence,{model:'',range:'',state:'WingMan · '+{en:'In app',nl:'In app',de:'In App',fr:'En ligne'}[code],aligned:true});
            await run("$('trafficPages').firstChild.click()");
            await checkLatency(code,'expanded');
            await capture(code+'-narrow',640,990);
            await run("advanced(false)");
            await checkLatency(code,'normal');
            await run("advanced(true)");
            await capture(code+'-phone',390,1000);
            await input('side',1);await input('side',0);
            assert.equal(await evaluate("$('follow').textContent.trim()"),label);
        }
        await capture('expanded-narrow',640,860);
        const modes=()=>evaluate("['apMode','vsMode'].map(id=>[$(id).dataset.state,$(id).querySelector('b').textContent,getComputedStyle($(id)).color])");
        const checkModes=async (ap,vs)=>{
            const actual=await modes();
            for(const [i,state] of [ap,vs].entries()){
                const token=state==='on'?'--live':state==='off'?'--red':'--faint';
                assert.equal(actual[i][0],state);
                assert.equal(actual[i][2],await evaluate("(()=>{const e=document.createElement('span');e.style.color='var("+token+")';document.body.append(e);const c=getComputedStyle(e).color;e.remove();return c})()"));
            }
        };
        await input('scene','ground');await checkModes('off','off');
        await input('scene','orbit');await checkModes('on','off');
        await capture('ap-vs',922,880);
        await click('ap');assert.ok((await evaluate("$('body').textContent")).includes('Vertical speed mode'));await click('close');
        await run('displayModes(null,undefined)');await checkModes('unknown','unknown');
        await input('scene','join');await checkModes('on','on');
        await click('observeOnly');
        assert.match(await evaluate("$('guideAction').textContent"),/Preview flight/);
        await click('follow');
        assert.equal(await evaluate("$('guideValues').hidden"),false);
        assert.equal(await evaluate("$('pilotGuide').dataset.kind"),'advice');
        assert.match(await evaluate("$('guideHeading').textContent"),/032°/);
        await click('language');await run("document.querySelector('[data-lang=nl]').click()");
        await capture('advice-nl',922,970);
        await click('compact');await capture('advice-compact-nl',510,285);await click('fullView');
        await click('heading');assert.equal(await evaluate("$('guideHeading').hidden"),true);await click('heading');
        await run("renderPilotGuide({mode:'observing',plan:null,why:'Waiting for fresh lead data'})");
        assert.ok(await evaluate("$('guideValues').hidden&&!$('guideValues').querySelector('b').textContent"));
        await run("renderPilotGuide({mode:'observing',useMach:true,plan:{ias:240,mach:.78,magneticHeading:359.8,altitudeFeet:14000,verticalSpeedFpm:-800}})");
        assert.ok(await evaluate("$('guideSpeed').textContent.includes('0.780')&&$('guideHeading').textContent.includes('000°')&&$('guideVs').textContent.includes('−800')"));
        await click('follow');await click('observeOnly');
        await input('scene','cockpit');
        assert.equal(await evaluate("$('pilotGuide').dataset.kind"),'action');
        assert.match(await evaluate("$('guideAction').textContent"),/Druk op de koersknop/);
        await capture('pilot-action-nl',922,960);
        await capture('pilot-action-narrow',390,1450);
        await call('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
        assert.equal(await evaluate("getComputedStyle($('guideAction')).animationName"),'none');
        await call('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
        await click('follow');assert.ok(await evaluate("$('pilotGuide').hidden"));
        const mcpGuide=async (instruction,states=['ok','ok','required','required','auto'])=>{
            const items=['CMD','A/T ARM','SPD INTV','HDG → 103°','V/S'].map((label,i)=>({label,key:'mode'+i,state:states[i]}));
            await run('renderPilotGuide('+JSON.stringify({mode:'pending',mcp:{items,instruction}})+')');
        };
        for(const [language,word] of [['nl','Druk'],['de','drücken'],['fr','Appuyez'],['en','Press']]){
            await run("Languages.select('"+language+"')");
            await mcpGuide("Press SPD INTV to show the speed.");
            await retry(()=>evaluate("$('guideAction').textContent.includes('"+word+"')"));
            const lamps=await evaluate("[...$('mcpChecks').children].map(el=>[el.dataset.state,getComputedStyle(el).animationName,getComputedStyle(el).color])");
            assert.deepEqual(lamps.map(el=>el[0]),['ok','ok','required','required','auto']);
            assert.deepEqual(lamps.map(el=>el[1]),['none','none','pilot-prompt','pilot-prompt','none']);
            assert.notEqual(lamps[0][2],lamps[2][2]);
            if(language==='nl'){
                await input('scene','ng3');
                assert.equal(await evaluate("$('mcpChecks').lastChild.dataset.state"),'required');
                await capture('mcp-nl',920,930);
                await click('compact');
                await capture('mcp-compact-nl',520,335);await click('fullView');
                await click('follow');assert.ok(await evaluate("$('pilotGuide').hidden"));
            }
            await mcpGuide("Select V/S on the MCP.",['ok','ok','ok','ok','required']);
            assert.equal(await evaluate("$('mcpChecks').lastChild.dataset.state"),'required');
            await call('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
            assert.equal(await evaluate("getComputedStyle($('mcpChecks').lastChild).animationName"),'none');
            await call('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
            await mcpGuide(null,Array(5).fill('ok'));
            assert.equal(await evaluate("$('mcpChecks').querySelectorAll('[data-state=ok]').length"),5);
            await run("renderPilotGuide({mode:'active'})");
            assert.ok(await evaluate("$('pilotGuide').hidden&&$('mcpChecks').children.length===0"));
        }
        await click('language');await run("document.querySelector('[data-lang=en]').click()");
        await input('scene','join');
        await capture('phone',390,1000);
        await click('more');await click('follow');await click('compact');await capture('compact',560,240);await click('fullView');
        await run("previewUpdate()");await capture('update',970,602);
        assert.equal(await evaluate("$('updateText').textContent"),await evaluate("demoRelease+' · Update in'"));
        await click('skip');
        await run("previewUpdate()");assert.equal(await evaluate("$('install').hidden"),false);
        await click('install');assert.equal(await evaluate("$('updateActions').hidden"),true);
        await input('scene','join');
        await click('favorite');assert.equal(await evaluate("$('favorite').getAttribute('aria-pressed')"),'true');
        await click('presets');await click('pathMode');await click('close');
        assert.equal(await evaluate("$('slotLabel').textContent"),'Route');
        await click('review');await capture('review',970,640);await click('close');
        await click('help');assert.match(await evaluate("$('body').textContent"),/A dash means the estimate is unavailable/);await click('close');
        await click('devHelp');assert.match(await evaluate("$('body').textContent"),/sends flight data to the developer/);
        assert.equal(await evaluate("$('body').querySelectorAll('input[type=checkbox]').length"),0);await click('close');
        await input('scene','rate');assert.equal(await evaluate("$('follow').disabled"),true);
        await click('simRate');assert.match(await evaluate("$('body').textContent"),/return to 1×/i);await click('close');
        await input('scene','route');await capture('route',970,620);
        await input('scene','orbit');await capture('orbit',970,602);
        await input('scene','lost');await capture('lost',640,600);
        await input('scene','join');
        for(const button of ['minimize','closeWindow']){
            await click(button);
            assert.ok(await evaluate("$('app').hidden&&!$('restorePreview').hidden"));
            await click('restorePreview');
            assert.ok(await evaluate("!$('app').hidden&&$('restorePreview').hidden"));
        }
        if(verify) await verifyControls({evaluate,run,input,click,capture});
        // Exercise the same controls with pointer and keyboard input. Select popups
        // can keep focus after a choice and must not leave the keyboard halo behind.
        await call('Emulation.setDeviceMetricsOverride',{width:970,height:960,deviceScaleFactor:1,mobile:false});
        await run("advanced(true);WindowView.choose('full');window.scrollTo(0,0)");
        const press=async(id)=>{
            const point=await evaluate("(()=>{const r=$('"+id+"').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()");
            for(const type of ['mousePressed','mouseReleased'])await call('Input.dispatchMouseEvent',{type,button:'left',clickCount:1,...point});
        };
        for(const id of ['pin','behind','autoResume','side','theme','smoothing']){
            if(id==='theme'||id==='smoothing'){
                await press(id);
                assert.ok(await evaluate("document.activeElement===$('"+id+"')"),'select received pointer focus');
                await input(id,id==='theme'?'dark':'auto');
                for(const type of ['keyDown','keyUp'])await call('Input.dispatchKeyEvent',{type,key:'Escape',code:'Escape',windowsVirtualKeyCode:27});
            }else await press(id);
            assert.equal(await evaluate("getComputedStyle($('"+id+"')).outlineStyle"),'none','mouse outline '+id);
        }
        await call('Input.dispatchKeyEvent',{type:'keyDown',key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
        await call('Input.dispatchKeyEvent',{type:'keyUp',key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
        assert.equal(await evaluate("getComputedStyle(document.activeElement).outlineStyle"),'solid','keyboard focus visible');
        await press('pin');
        await run("document.body.classList.add('native','ready');$('pilot').textContent='Pilot with a very long name';$('unread').hidden=false;$('unread').textContent='99';advanced(false)");
        const settle=()=>evaluate("new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(()=>r(true))))");
        for(const code of ['nl','de','fr','en']){
            await run("Languages.select('"+code+"')");
            for(const [layout,width] of [['full',896],['full',800],['narrow',548],['narrow',564],['compact',514],['compact',518]]){
                await call('Emulation.setDeviceMetricsOverride',{width,height:970,deviceScaleFactor:1,mobile:false});
                await run("WindowView.choose('"+layout+"');advanced(false)");
                await settle();
                const clipped=await evaluate(`(async()=>{
                    const why=$('why'), failures=[];
                    for(const reason of ['Connected to WingMan. No live position available.', 'Reconnecting to MSFS…',
                        'Select a live aircraft','Waiting for fresh lead data','Take off and climb to 500 ft AGL',
                        'Waiting for valid vertical speed from MSFS','Waiting for AP data','No 737 MCP data',
                        'PMDG? Check data sharing.','Lead speed mismatch']){
                        text('why',reason);
                        await Promise.resolve();
                        const box=why.getBoundingClientRect(),row=$('state').getBoundingClientRect();
                        if(!box.width||why.scrollWidth>why.clientWidth+1||why.scrollHeight>why.clientHeight+1||
                           box.right>row.right+1||box.bottom>row.bottom+1)failures.push(why.textContent);
                        if(document.documentElement.lang==='nl'&&reason.startsWith('Connected to WingMan')&&
                           (why.textContent!=='Online, geen positie'||box.height>14))failures.push('Dutch pilot status');
                    }
                    text('phase','No 737 MCP data');
                    await Promise.resolve();
                    const phase=$('phase');
                    if(phase.scrollWidth>phase.clientWidth+1)failures.push(phase.textContent);
                    render();
                    return failures;
                })()`);
                assert.deepEqual(clipped,[],code+' '+layout+' status at '+width+'px');
                await settle();
                const natural=await evaluate("$('app').offsetHeight");
                await call('Emulation.setDeviceMetricsOverride',{width,height:natural,deviceScaleFactor:1,mobile:false});
                await settle();
                const overflow=await evaluate(`[...document.querySelectorAll('main,header,.sharebar,#columns,#tracking,.instrument,.readout,.adjust,.actions,#pilotGuide,#traffic,footer,#mini')].filter(el=>el.offsetWidth&&(el.scrollWidth>el.clientWidth+1||el.scrollHeight>el.clientHeight+1)).map(el=>[el.id||el.className||el.tagName,el.scrollWidth-el.clientWidth,el.scrollHeight-el.clientHeight])`);
                assert.deepEqual(overflow,[],code+' '+layout+' '+width+'px');
                assert.ok(await evaluate("document.documentElement.scrollHeight<=innerHeight&&$('closeWindow').getBoundingClientRect().right<=innerWidth+1"));
                if(layout==='narrow'){
                    await click('toggleList');await settle();
                    assert.ok(await evaluate("$('aircraft').offsetWidth>0&&!$('tracking').offsetWidth"));
                    await run("document.querySelector('.target-row:not([hidden])').click()");
                    assert.ok(await evaluate("!$('aircraft').offsetWidth&&$('tracking').offsetWidth>0"));
                    await click('more');
                    for(let n=0;n<4;n++){
                        await run("$('settingsNav').children["+n+"].click()");
                        assert.ok(await evaluate("getComputedStyle($('advanced').children["+n+"]).visibility==='visible'"));
                    }
                    await click('more');
                }
            }
        }
        const setView=async(width,height)=>call('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
        await setView(548,860);
        await run("WindowView.choose('narrow');advanced(true);$('toggleList').click()");
        await settle();
        const n=await evaluate("$('traffic').children.length");
        const visiblePilots=await evaluate(`(()=>{
           const names=[];
           for(let page=0;page<20;page++){
              for(const row of $('traffic').children)if(row.offsetHeight)names.push(row.dataset.index);
              if($('trafficPages').lastChild.disabled)break;
              $('trafficPages').lastChild.click();
           }
           return names;
        })()`);
        assert.equal(new Set(visiblePilots).size,n,'all pilots are reachable without scrolling');
        await run("$('toggleList').click();$('followers').innerHTML='<span>Following you</span>'+Array.from({length:15},(_,i)=>'<b>Long pilot name '+i+' <em>10 NM</em></b>').join('')");
        await settle();
        assert.ok(await evaluate("!$('moreFollowers').hidden&&$('followers').scrollWidth<=$('followers').clientWidth+1"));
        await click('moreFollowers');await settle();
        assert.equal(await evaluate("$('body').children.length"),15);
        await click('close');
        for(const code of ['nl','fr','de','en']){
            await run("Languages.select('"+code+"')");
            const heights=[];
            for(let tab=0;tab<4;tab++){
                await run("$('settingsNav').children["+tab+"].click()");
                await settle();
                heights.push(await evaluate("$('app').offsetHeight"));
                const overflow=await evaluate("[...document.querySelectorAll('#advanced,#settingsNav,.setting,.preferences,.tools,.sharebar,.actions,header')].filter(e=>e.scrollWidth>e.clientWidth+1).map(e=>[e.id||e.className,e.scrollWidth-e.clientWidth])");
                assert.deepEqual(overflow,[],code+' settings '+tab);
            }
            assert.ok(heights.every(h=>h===heights[0]),code+' settings height changes');
        }
        await run("advanced(false);WindowView.choose('full');$('unread').hidden=false");
        await call('Emulation.setDeviceMetricsOverride',{width:548,height:510,deviceScaleFactor:1,mobile:false});
        await run("WindowView.choose('narrow');show('Messages',Array.from({length:75},(_,n)=>'<p>Message '+n+'</p>').join(''))");
        await settle();
        const seen=await evaluate(`(()=>{
           const texts=[];
           for(let page=0;page<75;page++){
              if($('dialog').offsetHeight>innerHeight)throw Error('Dialog overflow');
              for(const p of $('body').children)if(p.offsetHeight)texts.push(p.textContent);
              if($('dialogPages').lastChild.disabled)break;
              $('dialogPages').lastChild.click();
           }
           return texts;
        })()`);
        assert.deepEqual(seen,Array.from({length:75},(_,n)=>'Message '+n));
        await click('close');
        // Recreate the WebView's edge-to-edge surface at short and narrow sizes.
        await run("document.body.classList.add('native','ready');$('pilot').textContent='Pilot with a very long name';$('unread').hidden=false;$('unread').textContent='99';advanced(true)");
        for(const code of ['nl','de','fr','en']){
            await run("Languages.select('"+code+"')");
            for(const width of [922,851,640,510,491,441,390]){
                await call('Emulation.setDeviceMetricsOverride',{width,height:300,deviceScaleFactor:1,mobile:false});
                await run("WindowView.choose('"+ (width<=510?'compact':width<800?'narrow':'full') +"');window.scrollTo(0,document.body.scrollHeight)");
                const header=await evaluate(`(()=>{
                    const el=document.querySelector('header'),close=$('closeWindow').getBoundingClientRect();
                    return {y:el.getBoundingClientRect().top,visible:close.right<=innerWidth+1&&close.width>=32,
                      drag:getComputedStyle(el).webkitAppRegion,close:getComputedStyle($('closeWindow')).webkitAppRegion};
                })()`);
                assert.deepEqual(header,{y:0,visible:true,drag:'drag',close:'no-drag'},code+' window controls at '+width+'px');
            }
        }
        await input('theme','system');
        for(const value of ['light','dark','light']){
            await call('Emulation.setEmulatedMedia',{features:[{name:'prefers-color-scheme',value}]});
            await retry(()=>evaluate("document.documentElement.dataset.tone==='"+value+"'"));
        }
        assert.deepEqual(errors,[]);
    } finally {
        socket?.close(); edge.kill();
        const owned=await fs.realpath(profile);
        if(path.dirname(owned)===root && owned===profile && path.basename(owned).startsWith('wingman-preview-test-'))
            await fs.rm(owned,{recursive:true,force:true,maxRetries:8,retryDelay:200});
    }
}
main().catch(error=>{console.error(error);process.exitCode=1;});

async function verifyControls({evaluate,run,input,click,capture}) {
    const read=id=>evaluate("$('"+id+"').textContent");
    const pick=i=>run("document.querySelector('[data-index=\""+i+"\"]').click()");
    const checked=id=>evaluate("$('"+id+"').checked");
    assert.equal(await read('eta'),'00:45');
    await input('height',50);
    assert.equal(await read('eta'),'02:04');
    assert.match(await read('times'),/00:45.*02:04/);
    await capture('climbing',970,602);
    await input('height',-60);assert.match(await read('times'),/~/);
    await input('height',0);assert.equal(await read('eta'),'00:45');
    await input('behind',0.2);assert.notEqual(await read('eta'),'00:45');
    await input('behind',0.1);await input('side',-30);assert.notEqual(await read('eta'),'00:45');
    await input('side',0);
    for(const id of ['side','height']){
        await input(id,51);assert.equal(await read(id+'Value'),'+550 ft');
        const color=()=>evaluate("getComputedStyle($('"+id+"')).getPropertyValue('--offset-marker').trim()");
        assert.equal(await color(),'#ffcf64');
        await run("const e=$('"+id+"'),r=e.getBoundingClientRect();e.dispatchEvent(new PointerEvent('pointerup',{clientX:r.x+r.width/2,clientY:r.y+r.height/2}))");
        assert.equal(await color(),'#65d79e');assert.equal(await read(id+'Value'),'0 ft');
    }
    const before=await evaluate("$('marks').innerHTML");
    await click('orientation');assert.notEqual(await evaluate("$('marks').innerHTML"),before);
    assert.equal(await read('eta'),'00:45');await click('orientation');
    await click('ap');assert.match(await read('body'),/Selected heading/);await click('close');
    await click('etaDetail');assert.match(await read('body'),/Horizontal time/);await click('close');
    await click('presets');await run("document.querySelector('[data-preset=\"1\"]').click()");
    assert.equal(await read('sideValue'),'−300 ft');
    await click('presets');await click('savePreset');await input('side',0);await click('presets');
    await run("document.querySelector('[data-preset=\"0\"]').click()");assert.equal(await read('sideValue'),'−300 ft');await input('side',0);
    await click('more');await click('circleBelow');
    assert.match(await read('circleReading'),/1,100 ft AGL/);
    await input('circleHeight',1500);assert.match(await read('circleReading'),/1,600 ft AGL/);
    await click('circleBelow');
    for(const [i,n] of [[0,3],[1,5],[2,3],[3,8],[4,12]]){
        await pick(i);assert.match(await read('sampleReading'),/^3 samples/);
        await click('follow');assert.match(await read('sampleReading'),new RegExp('^'+n+' samples'));
        if(i===4) {
            assert.match(await read('eta'),/^01:/);
            await capture('distant',970,805);
            await input('smoothing','manual');await input('samples',7);assert.match(await read('sampleReading'),/^7 samples/);
            await click('manual');await input('maxMach','0.45');assert.match(await read('speedReading'),/Mach/);
            await capture('manual-narrow',640,883);await click('manual');await input('smoothing','auto');
        }
        await click('follow');
    }
    await pick(5);assert.equal(await read('eta'),'—');assert.ok(await evaluate("$('follow').disabled"));
    await pick(6);assert.ok(await evaluate("$('follow').disabled && !$('favorite').hidden"));
    assert.equal(await read('target-detail'),'WingMan · In app');
    assert.equal(await read('distance'),'—');
    await run("document.querySelector('[data-filter=wingman]').click()");assert.equal(await read('count'),'5');
    await run("document.querySelector('[data-filter=live]').click()");assert.equal(await read('count'),'6');
    await click('more');await input('scene','stable');assert.equal(await read('eta'),'00:00');
    assert.equal(await read('trendRate'),'Steady range');
    await input('scene','ahead');assert.equal(await read('eta'),'—');assert.equal(await read('phase'),'Ahead hold');
    assert.match(await read('times'),/^Position —Height /);
    assert.match(await read('trendRate'),/Closing|Opening/);
    assert.equal(await read('trendProjection'),'');
    await click('trend');assert.match(await read('dialog'),/how fast the gap changes now/);
    await run("$('dialog').close()");
    await input('scene','turn');assert.match(await read('sampleReading'),/^5 samples/);assert.equal(await read('eta'),'—');
    await input('scene','timing');assert.equal(await read('eta'),'00:45');
    assert.equal(await evaluate('latest.speed.count'),10); // 9 intervals with jitter span exactly 1.10 s
    assert.ok(await evaluate('latest.speed.span<=1.10001'));
    await input('scene','conflict');assert.equal(await read('eta'),'—');assert.ok(await evaluate("$('follow').disabled"));
    assert.equal(await read('trendRate'),'Gap change —');
    await click('trend');assert.match(await read('dialog'),/two speed readings/);
    await run("$('dialog').close()");
    await input('scene','open');assert.match(await read('trendRate'),/Opening/);assert.equal(await read('eta'),'—');
    await input('scene','climb');assert.equal(await read('eta'),'—');assert.equal(await read('phase'),'Climb paused');
    await input('scene','ground');assert.equal(await read('eta'),'—');assert.ok(await evaluate("$('follow').disabled"));
    await input('scene','lost');assert.equal(await read('phase'),'Waiting for Albatross');
    await click('returnSignal');assert.match(await read('phase'),/Following/);
    await input('scene','lost');await click('follow');await click('returnSignal');assert.equal(await read('phase'),'Ready to follow');
    if(await checked('autoResume'))await click('autoResume');
    await input('scene','lost');await click('returnSignal');assert.equal(await read('phase'),'Ready to follow');
    await click('autoResume');await click('follow');await pick(1);
    assert.equal(await read('target-name'),'Albatross');assert.ok(await evaluate("$('dialog').open"));await click('close');
    await run("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");assert.equal(await read('phase'),'Ready to follow');
    await click('toggleList');await capture('focus',740,610);
    await click('toggleList');await click('sharing');assert.ok(await evaluate("$('followers').hidden"));
    await click('sharing');await click('more');await click('autoUpdate');await run('previewUpdate()');
    assert.ok(await evaluate("$('countdown').hidden"));await click('install');assert.equal(await read('version'),await evaluate('demoRelease'));
    await input('theme','system');assert.equal(await evaluate('document.documentElement.dataset.tone=== (system.matches?"dark":"light")'),true);
    console.log('Passed preview interaction and alignment checks');
}
