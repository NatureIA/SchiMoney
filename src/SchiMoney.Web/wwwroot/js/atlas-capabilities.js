/* Optional capability guide: fills a draft only. No submit, API, or financial state changes. */
(() => {
  'use strict';
  const guide=document.getElementById('atlasChatCapabilities');
  const question=document.getElementById('atlasAiQuestion');
  if(!guide||!question)return;
  const feedback=guide.querySelector('.atlas-capabilities-feedback');
  const topics=[...guide.querySelectorAll('.atlas-capabilities-topic')];
  function notice(text){feedback.textContent=text;feedback.hidden=!text;}
  topics.forEach(topic=>topic.addEventListener('toggle',()=>{
    if(topic.open)topics.forEach(other=>{if(other!==topic)other.open=false;});
  }));
  guide.querySelectorAll('[data-example]').forEach(button=>button.addEventListener('click',()=>{
    if(question.disabled){notice('Aguarde a conclusão da solicitação atual.');return;}
    if(question.value.trim()){notice('Você já tem uma mensagem digitada. Envie ou limpe o campo antes de escolher outro exemplo.');return;}
    question.value=button.dataset.example;
    notice('');
    guide.open=false;
    question.focus();
  }));
  guide.addEventListener('toggle',()=>{if(!guide.open){notice('');topics.forEach(topic=>{topic.open=false;});}});
})();
