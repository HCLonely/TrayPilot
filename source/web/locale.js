'use strict';

// 语言包文件名是设置的稳定标识，可以包含下划线，也可以是任意自定义名称。
// 只有排序和 HTML lang 使用校验过的区域，避免非法标识中断整页渲染。
let cachedLocale;
function displayLocale(){
 const code=state.language||'en-US';
 if(cachedLocale?.code===code){
  return cachedLocale;
 }
 const tag=code.replaceAll('_','-');
 let locale='en-US';
 try{
  const [supported]=Intl.Collator.supportedLocalesOf([tag]);
  if(supported){
   locale=supported;
  }
 }catch(error){
  if(!(error instanceof RangeError)){
   throw error;
  }
 }
 cachedLocale={
  code,locale,
  english:!/^zh(?:-|$)/i.test(tag),
  compare:new Intl.Collator(locale).compare
 };
 return cachedLocale;
}

function useEnglish(){
 return displayLocale().english;
}

function rehideText(count){
 if(useEnglish()){
  return {
   label:`Hide again (${count})`,
   title:`Hide only the ${count} still-visible ${count===1?'icon':'icons'} restored during this session`
  };
 }
 return {
  label:`再次隐藏 (${count})`,
  title:`仅隐藏本次运行中已恢复且仍可见的 ${count} 个普通图标`
 };
}
