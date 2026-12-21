let systemCurrent=1,systemFilter='all',systemDetailIdentity='';
const systemNodes=new Map(),systemDialogFocus=new Map();
paths.check='M8 12l3 3 5-6M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0';
const systemWords={
 title:['系统图标','System icons'],subtitle:['按你的习惯，整理主任务栏上的系统控件。','Arrange the system controls on your main taskbar.'],
 restore:['恢复全部系统图标','Restore all system icons'],scheme:['识别方案','Discovery method'],retry:['重试连接','Retry connection'],reconnect:['重新识别','Identify again'],
 connected:['系统图标已连接 · 主任务栏','System icons connected · Main taskbar'],connecting:['正在识别系统图标…','Identifying system icons…'],failed:['暂时无法连接 · 显示设置已保留','Connection unavailable · Preferences retained'],
 rebind:['重新绑定','Rebind'],checkBindings:['部分系统图标设置可能已失效','Check system icon preferences'],
 missingAfterUpdate:['Windows 更新后持续未识别','Not detected since Windows update'],
 ineffective:['显示设置持续未生效','Preference not applied'],
 rebindHelp:['点击“重新绑定”，再次识别主任务栏并应用已保存的设置。','Rebind to identify taskbar controls again and apply saved preferences.'],
 rebindFallback:['若仍未生效，请检查 Windows 设置或切换识别方案。','If this does not work, check Windows settings or try another discovery method.'],
 connectionWarning:['任务栏连接异常，建议重新绑定','Taskbar connection issue. Try rebinding.'],
 unresolved:['部分设置仍未生效，请检查系统设置或切换识别方案。','Some preferences remain unapplied. Check Windows settings or try another discovery method.'],
 rebound:['系统图标已重新绑定，显示设置已生效。','System icons rebound. Preferences applied.'],
 waitingAfterReconnect:['已连接，暂未出现的控件将在出现后应用设置。','Connected. Preferences for absent controls will apply when they appear.'],
 connectingHelp:['首次使用或 Windows 更新后，可能需要联网准备兼容资源。','First use or a Windows update may require downloading compatibility resources.'],
 modern:['新版兼容方案','Modern compatibility method'],legacy:['旧方案','Legacy method'],
 all:['全部','All'],common:['常用控件','Common'],indicators:['状态提示','Indicators'],taskbar:['任务栏','Taskbar'],
 guide:['开关开启 = 显示图标','Switch on = Show icon'],missingHint:['当前未出现的控件仍可预设显示偏好','Visibility preferences can be set for absent controls'],autoSaved:['选择自动保存','Preferences save automatically'],
 details:['控件详情','Control details'],mainTaskbar:['主任务栏','Main taskbar'],independent:['仅管理主任务栏 · 系统控件独立保存','Main taskbar only · System preferences saved separately'],independentHelp:['系统选择独立保存，普通规则暂停不影响此页。','System preferences are saved separately. Pausing application rules does not affect these controls.'],unaffected:['不影响普通软件图标与隐藏规则','Application icons and hide rules keep their preferences'],
 show:['显示','Show'],hide:['隐藏此控件','Hide this control'],showAction:['恢复显示','Show this control'],
 forceShow:['强制显示','Force show'],forceHelp:['开启后阻止系统隐藏此图标，返回本机后继续实时更新。','Keep this icon visible when Windows tries to hide it, and resume live updates when returning locally.'],forceLocked:['请先恢复此图标的显示，再开启强制显示。','Show this control before enabling force show.'],forceHideLocked:['请先关闭强制显示，再隐藏此图标。','Turn off force show before hiding this control.'],forceScenario:['适用于 RDP 远程桌面等导致本机语言栏或附加图标自动消失的场景。','Useful for scenarios such as RDP remote desktop, where the local language bar or supplementary icons may automatically disappear.'],
 saveTitle:['独立保存系统选择','System preferences are saved separately'],saveHelp:['恢复此项会清除它的隐藏选择；普通图标与隐藏规则不受影响。退出时是否恢复由设置决定。','Showing a control clears its hide preference. Application icons and rules keep their preferences. Exit behavior follows your settings.'],
 waitingTitle:['出现后自动应用','Apply when the control appears'],waitingHelp:['当前未出现不等于识别失败。可预设隐藏；语言栏及附加图标也可预设强制显示，出现后自动应用。','An absent control is not a discovery failure. Hide preferences apply when it appears; language controls also support force show.'],
 sharedTitle:['麦克风与定位共享提示','Shared microphone and location indicator'],sharedHelp:['部分系统使用同一枚提示图标。需要同时隐藏麦克风与定位，才能隐藏共享提示。','Some Windows environments share one indicator. Both microphone and location must be hidden to hide it.'],
 unavailable:['连接恢复前，显示开关暂不可操作。请重试连接或切换识别方案。','Visibility switches are unavailable until connected. Retry or choose another discovery method.'],
 diagnostic:['连接诊断','Connection diagnostics'],undo:['撤销上次修改','Undo last change'],saving:['正在保存，等待任务栏确认…','Saving · Waiting for taskbar acknowledgement…'],saved:['系统图标选择已保存','System icon preference saved'],restored:['已恢复系统控件，并清除全部系统隐藏选择','System icons restored and all system hide preferences cleared'],undone:['已撤销上次系统图标修改','Last system icon change undone'],
 methodHelp:['根据当前 Windows 环境选择兼容方式。','Choose a method for your Windows environment.'],methodTitle:['系统图标识别方式','System icon discovery method'],recommended:['推荐','Recommended'],
 modernHelp:['适配新版任务栏。首次使用或 Windows 更新后，可能需要联网准备兼容资源。','Supports the modern taskbar. First use or a Windows update may require downloading compatibility resources.'],
 legacyHelp:['新版方案无法连接时，可尝试此方案。具体可识别项目取决于当前 Windows 环境。','Try this method if the modern method cannot connect. Supported controls depend on your Windows environment.'],
 reconnectTitle:['切换后会重新识别','Changing the method reconnects'],reconnectHelp:['保留已保存的系统图标隐藏及强制显示选择，连接成功后重新应用。普通软件图标与规则不受影响。','Keep saved hide and force-show preferences and apply them after connecting. Application icons and rules keep their preferences.'],
 saveMethod:['保存并重新识别','Save and reconnect'],cancel:['取消','Cancel'],close:['关闭','Close'],
 restoreTitle:['恢复全部系统图标？','Restore all system icons?'],restoreHelp:['恢复主任务栏的系统控件，并清除全部系统隐藏选择，包括尚未出现的项目。强制显示设置会保留。','Restore system controls and clear all hide preferences, including absent controls. Force-show preferences are retained.'],restoreConfirm:['恢复并清除隐藏选择','Restore and clear preferences'],
 recognized:['项当前识别','recognized'],hidden:['项已隐藏','hidden'],waiting:['项等待出现后隐藏','waiting to hide'],configurable:['12 项可配置','12 configurable controls'],retained:['项显示设置已保留，连接成功后重新应用。','visibility preferences retained; applied after connecting.']
};
const st=k=>(systemWords[k]||[k,k])[state.language==='en-US'?1:0];
const systemState=()=>state.system||{items:[],requested:0,found:0,hidden:0,connected:false};
const systemItem=bit=>systemState().items.find(i=>i.bit===bit);
const bitCount=value=>{let n=0;for(;value;value&=value-1)n++;return n};
function createSystemCard(item){
 const card=document.createElement('div');card.className='system-card';card.dataset.bit=item.bit;card.tabIndex=0;
 card.innerHTML='<div class="system-card-top"><span class="system-glyph"><img alt=""></span><strong></strong><button class="system-switch" role="switch"></button></div><p class="system-status"></p>';
 card.onclick=e=>{if(!e.target.closest('button'))chooseSystem(item.bit)};
 card.onkeydown=e=>{if(e.target!==card)return;if(['Enter',' '].includes(e.key)){e.preventDefault();chooseSystem(item.bit)}else if(['ArrowRight','ArrowLeft','ArrowDown','ArrowUp','Home','End'].includes(e.key)){e.preventDefault();const cards=[...$('#systemEntries').children].filter(c=>!c.hidden);const index=cards.indexOf(card),columns=getComputedStyle($('#systemEntries')).gridTemplateColumns.split(' ').length;const next=e.key==='Home'?0:e.key==='End'?cards.length-1:index+({ArrowRight:1,ArrowLeft:-1,ArrowDown:columns,ArrowUp:-columns}[e.key]);const target=cards[Math.max(0,Math.min(cards.length-1,next))];chooseSystem(Number(target.dataset.bit));target.focus()}};
 card.querySelector('button').onclick=()=>toggleSystem(item.bit);return card;
}
function patchSystemGlyph(node,item){const img=node.querySelector('img');setAttr(img,'src',item.image);node.classList.toggle('native-image',!!item.imageNative)}
function chooseSystem(bit){systemCurrent=bit;renderSystem();systemNodes.get(bit)?.focus({preventScroll:true})}
function filterSystem(value){systemFilter=value;renderSystem()}
function systemStatus(item){
 const sys=systemState();
 if(sys.connecting||!(sys.warnings&item.bit))return item.status;
 return st(sys.found&item.bit?'ineffective':'missingAfterUpdate');
}
function renderSystem(){
 const sys=systemState();if(!sys.items.length)return;
 $('#systemPage').querySelectorAll('[data-system-text]').forEach(n=>setText(n,st(n.dataset.systemText)));
 document.querySelectorAll('.system-dialog [data-system-text]').forEach(n=>setText(n,st(n.dataset.systemText)));
 document.querySelectorAll('.system-dialog .close-btn').forEach(n=>setAttr(n,'aria-label',st('close')));
 for(const theme of ['light','dark']){const b=$('#system-'+theme);setText(b,t(theme));b.classList.toggle('active',state.theme===theme);setAttr(b,'aria-pressed',String(state.theme===theme));setAttr(b,'aria-label',t(theme))}
 const connecting=sys.connecting||sys.working&&!sys.connected;
 const attention=!!(sys.warnings||sys.connectionWarning);
 const badge=$('#systemNavWarning');
 setProperty(badge,'hidden',!attention);
 const title=st(sys.connectionWarning?'connectionWarning':'checkBindings');
 setAttr(badge,'title',title);
 setAttr(badge.parentElement,'aria-label',t('systemNav')+(attention?' · '+title:''));
 const affected=sys.items.filter(item=>sys.warnings&item.bit).map(item=>item.name).join(state.language==='en-US'?', ':'、');
 $('#systemConnection').classList.toggle('needs-rebind',attention&&!connecting);
 $('#systemConnection').classList.toggle('loading',connecting);$('#systemConnection').classList.toggle('failed',!connecting&&!sys.connected);
 setHtml($('#systemConnectionIcon'),icon(connecting?'refresh':attention?'ruleWarning':sys.connected?'check':'info'));
 setText($('#systemConnectionTitle'),connecting?st('connecting'):attention?title:st(sys.connected?'connected':'failed'));
 setText($('#systemConnectionDescription'),connecting?st('connectingHelp'):attention?(affected?affected+' · ':'')+st('rebindHelp'):st(sys.legacy?'legacy':'modern'));
 setText($('#systemReconnect'),st(attention?'rebind':sys.connected?'reconnect':'retry'));
 setText($('#systemSummary'),sys.connected?`${bitCount(sys.found)} ${st('recognized')} · ${bitCount(sys.hidden&sys.found)} ${st('hidden')} · ${bitCount(sys.requested&~sys.found)} ${st('waiting')} · ${st('configurable')}`:`${bitCount(sys.requested|sys.forcedShown)} ${st('retained')}`);
 $('#systemPage').querySelectorAll('[data-system-filter]').forEach(n=>{n.classList.toggle('active',n.dataset.systemFilter===systemFilter);setAttr(n,'aria-pressed',String(n.dataset.systemFilter===systemFilter))});
 const container=$('#systemEntries');
 for(const item of [...sys.items].sort((a,b)=>({common:0,indicators:1,taskbar:2}[a.group]-{common:0,indicators:1,taskbar:2}[b.group])||a.bit-b.bit)){
  let card=systemNodes.get(item.bit);if(!card){card=createSystemCard(item);systemNodes.set(item.bit,card);container.append(card)}
  setProperty(card,'hidden',systemFilter!=='all'&&item.group!==systemFilter);card.classList.toggle('selected',item.bit===systemCurrent);
  const label=systemStatus(item);
  card.classList.toggle('needs-rebind',!connecting&&!!(sys.warnings&item.bit));
  setAttr(card,'aria-label',item.name+' · '+label);setText(card.querySelector('strong'),item.name);setAttr(card.querySelector('strong'),'title',item.name);patchSystemGlyph(card.querySelector('.system-glyph'),item);
  const button=card.querySelector('button');setAttr(button,'aria-checked',String(!(sys.requested&item.bit)));setAttr(button,'aria-label',st('show')+' '+item.name);
  const status=card.querySelector('p');setText(status,label);setAttr(status,'title',label);status.classList.toggle('is-hidden',item.state==='systemNativeHidden');status.classList.toggle('waiting',item.state==='systemNativeWaiting'||item.state==='systemSharedIndicator');
 }
 patchSystemDetails();updateSystemBusy();
}
function patchSystemDetails(){
 const item=systemItem(systemCurrent);if(!item)return;
 const sys=systemState(),body=$('#systemDetail'),identity=systemCurrent+'|'+state.language;
 if(identity!==systemDetailIdentity){systemDetailIdentity=identity;setHtml(body,'<div class="system-hero"><span class="system-glyph"><img alt=""></span><div><h3></h3><p></p></div></div><p class="system-explanation"></p><div class="system-infobox system-force"><div class="system-force-heading"><strong id="systemForceLabel"></strong><button id="systemForceShow" class="system-switch" role="switch" aria-labelledby="systemForceLabel" aria-describedby="systemForceHelp" onclick="toggleSystemForceShow()"></button></div><p id="systemForceHelp"></p><p class="system-force-missing"></p></div><div class="system-infobox system-missing"><strong></strong><p></p></div><div class="system-infobox system-shared"><strong></strong><p></p></div><div class="system-infobox system-save"><strong></strong><p></p></div><p class="system-unavailable"></p><details class="system-technical"><summary></summary><pre></pre></details>')}
 patchSystemGlyph(body.querySelector('.system-glyph'),item);setText(body.querySelector('h3'),item.name);setText(body.querySelector('.system-hero p'),systemStatus(item));setText(body.querySelector('.system-explanation'),item.description);
 setProperty(body.querySelector('.system-force'),'hidden',![256,512].includes(systemCurrent));setText($('#systemForceLabel'),st('forceShow'));setText($('#systemForceHelp'),st(sys.requested&systemCurrent?'forceLocked':'forceHelp'));setText(body.querySelector('.system-force-missing'),st('forceScenario'));setAttr($('#systemForceShow'),'aria-checked',String(!!(sys.forcedShown&systemCurrent)));
 for(const [selector,title,help] of [['.system-missing','waitingTitle','waitingHelp'],['.system-shared','sharedTitle','sharedHelp'],['.system-save','saveTitle','saveHelp']]){const box=body.querySelector(selector);setText(box.querySelector('strong'),st(title));setText(box.querySelector('p'),st(help))}
 const warning=!!(sys.warnings&item.bit);
 const missing=body.querySelector('.system-missing');
 setProperty(missing,'hidden',!sys.connected||(!warning&&!!(sys.found&item.bit)));
 if(warning){
  setText(missing.querySelector('strong'),st('rebind'));
  setText(missing.querySelector('p'),st('rebindHelp')+' '+st('rebindFallback'));
 }
 setProperty(body.querySelector('.system-shared'),'hidden',!(systemCurrent&48));
 setText(body.querySelector('.system-unavailable'),st('unavailable'));setProperty(body.querySelector('.system-unavailable'),'hidden',sys.connected);
 const technical=body.querySelector('.system-technical');setProperty(technical,'hidden',!sys.error&&!sys.diagnostic);setText(technical.querySelector('summary'),st('diagnostic'));setText(technical.querySelector('pre'),[sys.error,sys.diagnostic].filter(Boolean).join('\n'));
 setText($('#systemToggleSelected'),st(sys.requested&systemCurrent?'showAction':'hide'));
}
function updateSystemBusy(){
 const sys=systemState(),working=pending>0||state.busy||sys.working||sys.connecting;
 $('#systemPage').querySelectorAll('[data-system-command]').forEach(n=>setProperty(n,'disabled',working||n.hasAttribute('data-system-connected')&&!sys.connected||n.id==='systemUndo'&&!sys.undo||n.id==='systemToggleSelected'&&!!(sys.forcedShown&systemCurrent)));
 $('#systemPage').querySelectorAll('.system-card .system-switch').forEach(n=>{const forced=!!(sys.forcedShown&Number(n.closest('.system-card').dataset.bit));setProperty(n,'disabled',working||!sys.connected||forced);setAttr(n,'title',forced?st('forceHideLocked'):'')});
 const force=$('#systemForceShow');if(force)setProperty(force,'disabled',working||!sys.connected||![256,512].includes(systemCurrent)||!!(sys.requested&systemCurrent));
 setAttr($('#systemToggleSelected'),'title',sys.forcedShown&systemCurrent?st('forceHideLocked'):'');
 document.querySelectorAll('.system-dialog button,.system-dialog input').forEach(n=>setProperty(n,'disabled',working));
 setAttr($('#systemEntries'),'aria-busy',String(working));setProperty($('#systemUndo'),'hidden',!sys.undo);
 setText($('#systemBusyNote'),st(sys.working&&sys.connected||pendingAction==='systemToggle'||pendingAction==='systemForceShow'||pendingAction==='systemRestore'||pendingAction==='systemUndo'?'saving':'connecting'));
 $('#systemBusyNote').classList.toggle('show',state.page==='system'&&(sys.working||pending>0&&pendingAction.startsWith('system')));
}
async function systemRequest(action,data={}){
 if(pending||state.busy||systemState().working||systemState().connecting)throw Error(t('busy'));
 const focus=document.activeElement,card=focus.closest('.system-card');if(card)card.focus({preventScroll:true});
 pending++;pendingAction=action;updateBusy();
 try{return await send(action,data)}finally{pending--;pendingAction='';updateBusy();if(focus.isConnected&&!focus.disabled&&(document.activeElement===card||document.activeElement===document.body))focus.focus({preventScroll:true})}
}
async function toggleSystem(bit=systemCurrent){systemCurrent=bit;renderSystem();try{await systemRequest('systemToggle',{bit,show:!!(systemState().requested&bit)});toast(st('saved'))}catch(e){toast(e.message,true)}}
async function toggleSystemForceShow(){try{await systemRequest('systemForceShow',{bit:systemCurrent,enabled:!(systemState().forcedShown&systemCurrent)});toast(st('saved'))}catch(e){toast(e.message,true)}}
function showSystemResult(result){
 if(result?.unresolved)toast(st('unresolved'),true);
 else if(result?.waiting)toast(st('waitingAfterReconnect'));
 else toast(st(systemState().requested||systemState().forcedShown?'rebound':'connected'));
}
async function reconnectSystem(){
 try{showSystemResult(await systemRequest('systemReconnect'))}
 catch(e){toast(e.message,true)}
}
async function undoSystem(){try{await systemRequest('systemUndo');toast(st('undone'))}catch(e){toast(e.message,true)}}
function openSystemDialog(id){if(pending||state.busy||systemState().working||systemState().connecting)return;const dialog=$('#'+id);systemDialogFocus.set(id,document.activeElement);setText(dialog.querySelector('.error'),'');if(id==='systemSchemeDialog')setProperty(dialog.querySelector('input[value="'+(systemState().legacy?'legacy':'modern')+'"]'),'checked',true);dialog.showModal();updateSystemBusy();dialog.querySelector('[data-system-cancel]').focus()}
function closeSystemDialog(id){if(!pending&&!state.busy&&!systemState().working)$('#'+id).close()}
for(const id of ['systemSchemeDialog','systemRestoreDialog']){
 const dialog=$('#'+id);dialog.addEventListener('cancel',e=>{if(pending||state.busy||systemState().working)e.preventDefault()});dialog.addEventListener('close',()=>{if(!dialog.open)systemDialogFocus.get(id)?.focus({preventScroll:true})});
 dialog.querySelector('form').onsubmit=async e=>{e.preventDefault();const scheme=id==='systemSchemeDialog';try{const result=await systemRequest(scheme?'systemScheme':'systemRestore',scheme?{legacy:dialog.querySelector('input:checked').value==='legacy'}:{});dialog.close();if(scheme)showSystemResult(result);else toast(st('restored'))}catch(error){const node=dialog.querySelector('.error');setText(node,error.message);node.focus()}};
}
renderSystem();
