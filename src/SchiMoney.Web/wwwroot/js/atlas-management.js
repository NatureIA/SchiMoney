/* ATLAS: management of existing records, separate from queries and creation. */
(() => {
  'use strict';
  const norm=s=>String(s||'').normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().replace(/\s+/g,' ').trim();
  const months=['janeiro','fevereiro','marco','abril','maio','junho','julho','agosto','setembro','outubro','novembro','dezembro'];
  const fieldNames={amount:'Valor',name:'Nome / descrição',category:'Categoria',type:'Tipo de despesa',method:'Forma de pagamento / recebimento',date:'Data de referência',due:'Vencimento / previsão',receivedDate:'Data de recebimento',notes:'Observações',reference:'Referência'};
  const fields=op=>op.startsWith('expense-')?['amount','name','category','type','method','date','due','notes']:['amount','name','method','date','due','receivedDate','reference','notes'];
  function intent(text){
    let s=norm(text).replace(/^(?:(?:atlas|por favor|pode|poderia|quero|preciso|me ajude a)[,\s]+)*/,'').replace(/[.!]+$/,'');
    if(!s||s.endsWith('?')||/^(?:como|onde|quanto|qual|quais|nao|se|liste|mostre|consulte|registre|cadastre|lance|comprei|gastei)\b/.test(s))return null;
    let op='',target='',field='',value='';
    const edit=s.match(/^(?:altere|alterar|edite|editar|corrija|corrigir|mude|mudar|atualize|atualizar)\s+(?:(?:o |a )?(valor|descricao|nome|categoria|tipo|forma de pagamento|forma de recebimento|data de referencia|vencimento|previsao de recebimento|data de recebimento|observacoes|referencia)\s+(?:da |do |de ))?(?:a |o |uma |meu |minha )?(despesa|receita)\b\s*(.*)$/);
    if(edit){
      op=edit[2]==='despesa'?'expense-edit':'revenue-edit';target=edit[3];
      const map={'valor':'amount','descricao':'name','nome':'name','categoria':'category','tipo':'type','forma de pagamento':'method','forma de recebimento':'method','data de referencia':'date','vencimento':'due','previsao de recebimento':'due','data de recebimento':'receivedDate','observacoes':'notes','referencia':'reference'};
      field=map[edit[1]]||'';
      if(field){const change=target.match(/^(.*?)\s+para\s+(.+)$/);if(change){target=change[1];value=change[2];}}
      // Keep entered capitalization/accents for text fields where possible.
      if(value){const raw=text.match(/\s+para\s+(.+?)\s*[.!]?$/i);if(raw)value=raw[1];}
    }else{
      const status=s.match(/^(?:marque|marcar|coloque|colocar|volte|voltar|reverta|reverter|deixe|deixar|confirme|confirmar)\s+(?:a |o |uma |meu |minha )?(.*?)\s+(?:como|para)\s+(paga|pago|quitada|quitado|pendente|recebida|recebido|a receber)$/);
      if(status){
        target=status[1];
        const revenue=/\breceita\b/.test(target)||/^(recebid[ao]|a receber)$/.test(status[2]);
        if((revenue&&/^(pag[ao]|quitad[ao])$/.test(status[2]))||(/\bdespesa\b/.test(target)&&/^(recebid[ao]|a receber)$/.test(status[2])))return {error:'Use Pago/Pendente para despesas e Recebido/A receber para receitas.'};
        op=revenue?(status[2]==='pendente'||status[2]==='a receber'?'revenue-unreceive':'revenue-receive'):(status[2]==='pendente'?'expense-unpay':'expense-pay');
      }else{
        const receipt=s.match(/^(?:recebi|confirme (?:o )?recebimento (?:da |do |de )|confirmar (?:o )?recebimento (?:da |do |de ))\s*(.+)$/);
        const undo=s.match(/^(?:desfaca|desfazer|estorne|estornar)\s+(?:o )?(pagamento|recebimento)\s+(?:da |do |de )?(.+)$/);
        const pay=s.match(/^(?:dar baixa|de baixa|baixe|baixar)\s+(?:na |no |em )?(.+)$/);
        const existing=s.match(/^(?:paguei|quitei)\s+(.+?\b(?:cadastrad[ao]|registrad[ao]|pendente|que estava pendente))\b(.*)$/);
        if(receipt){op='revenue-receive';target=receipt[1];}
        else if(undo){op=undo[1]==='pagamento'?'expense-unpay':'revenue-unreceive';target=undo[2];}
        else if(pay){op=/\breceita\b/.test(pay[1])?'revenue-receive':'expense-pay';target=pay[1];}
        else if(existing&&!/\b(?:r\$|reais|no pix|em dinheiro|no credito|no debito)\b/.test(s)){op='expense-pay';target=existing[1]+' '+existing[2];}
        else return null;
      }
    }
    if(/\b(?:todas|todos|em lote|seguintes|futuras|futuros|serie inteira|parcelamento inteiro)\b/.test(target))return {error:'Por segurança, o Chat altera somente um lançamento por vez. Para modificar um grupo ou uma série inteira, use o formulário correspondente.'};
    let year=null,month=null;
    const period=target.match(new RegExp('\\s+(?:de|em|do mes de|no mes de)\\s+('+months.join('|')+')(?:\\s+(?:de\\s+)?(20\\d{2}|2100))?$'));
    if(period){month=months.indexOf(period[1])+1;year=period[2]?Number(period[2]):null;target=target.slice(0,period.index);}
    const numeric=target.match(/\s+(?:de|em)\s+(0?[1-9]|1[0-2])\/(20\d{2}|2100)$/);
    if(numeric){month=Number(numeric[1]);year=Number(numeric[2]);target=target.slice(0,numeric.index);}
    target=target.replace(/^(?:(?:a|o|uma|um|meu|minha|da|do|de|despesa|receita|conta|parcela)\s+)+/,'').replace(/\b(?:que estava pendente|cadastrad[ao]|registrad[ao]|pendente)\b/g,'').trim().replace(/^(?:(?:a|o|da|do|de)\s+)+/,'');
    if(!target&&/^(?:paguei|quitei)\b/.test(s))return null;
    return {operation:op,term:target,year,month,field,value};
  }
  function create({item,request}){
    let pending=null;
    function say(text){const bubble=item(text,'assistant');if(bubble?.classList)bubble.classList.add('atlas-management-reply');}
    const reset=()=>{pending=null;};
    async function search(command){
      if(command.error){say(command.error);return;}
      if(!command.term){say('Informe o nome do lançamento, por exemplo: “Marque a despesa de energia como paga”.');return;}
      const data=await request('Search',{operation:command.operation,term:command.term,year:command.year,month:command.month});
      if(data.error){say(data.error);return;}
      pending={...command,candidates:data.candidates,stage:'select'};
      if(data.candidates.length===1){await select(0);return;}
      say('Encontrei mais de um lançamento. Qual deseja alterar? Responda com o número ou “cancelar”.\n\n'+data.candidates.map((x,i)=>(i+1)+'. '+x.label).join('\n'));
    }
    async function select(index){
      const c=pending.candidates[index];pending.selection=c;
      if(pending.operation.endsWith('-edit')){
        if(pending.field&&fields(pending.operation).includes(pending.field)&&pending.value){await preview();return;}
        pending.stage='field';
        say('Selecione o campo que deseja alterar:\n\n'+c.label+'\n\n'+fields(pending.operation).map((f,i)=>(i+1)+'. '+fieldNames[f]).join('\n'));
      }else await preview();
    }
    async function preview(){
      const p=pending;
      const data=await request('Preview',{token:p.selection.token,field:p.field||'',value:p.value||''});
      if(data.error){reset();say(data.error);return;}
      p.stage='confirm';p.confirmation=data.preview.token;
      say('Confira antes de salvar:\n\n'+data.preview.label+'\n\nAntes: '+data.preview.before+'\nDepois: '+data.preview.after+'\n\n'+data.preview.scope+'\nResponda “confirmar” para salvar ou “cancelar”.');
    }
    async function handle(text,{creation=false,independent=false,expenseDraft=false}={}){
      const command=intent(text),n=norm(text);
      if(expenseDraft)return false;
      if(command){reset();await search(command);return true;}
      if(!pending)return false;
      if(creation){reset();return false;}
      if(independent)return false;
      if(/^(cancelar|cancela|desistir|nao)[.!]?$/.test(n)){reset();say('Alteração cancelada. Nenhum dado foi modificado.');return true;}
      if(pending.stage==='select'){
        const i=/^\d+$/.test(n)?Number(n)-1:-1;
        if(i<0||i>=pending.candidates.length){say('Responda com o número do lançamento ou “cancelar”.');return true;}
        await select(i);return true;
      }
      if(pending.stage==='field'){
        const list=fields(pending.operation);
        const index=/^\d+$/.test(n)?Number(n)-1:list.findIndex(f=>norm(fieldNames[f])===n);
        if(index<0||index>=list.length){say('Escolha o número do campo ou “cancelar”.');return true;}
        pending.field=list[index];pending.stage='value';say('Qual é o novo valor de '+fieldNames[pending.field].toLowerCase()+'?');return true;
      }
      if(pending.stage==='value'){pending.value=text.trim();await preview();return true;}
      if(pending.stage==='confirm'){
        if(!/^(confirmar|confirmo|sim|pode salvar)[.!]?$/.test(n)){say('Para salvar a alteração apresentada, responda “confirmar” ou “cancelar”.');return true;}
        const data=await request('Confirm',{token:pending.confirmation});
        reset();say(data.error||data.answer||'Não consegui confirmar o resultado. Confira o lançamento.');return true;
      }
      return false;
    }
    return {handle,reset,active:()=>!!pending};
  }
  window.AtlasManagement=Object.freeze({intent,create});
})();
