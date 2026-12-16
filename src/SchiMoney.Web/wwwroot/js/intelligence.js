(() => {
  'use strict';

  const form = document.getElementById('atlasAiForm');
  if (!form) return;
  const chat = document.querySelector('.atlas-ai-chat');
  const messages = document.getElementById('atlasAiMessages');
  const question = document.getElementById('atlasAiQuestion');
  const submit = document.getElementById('atlasAiSubmit');
  const status = document.getElementById('atlasAiStatus');
  const clear = document.getElementById('atlasAiClear');
  const token = form.querySelector('input[name="__RequestVerificationToken"]');
  let lastQuery = null;
  let busy = false;
  const money = n => new Intl.NumberFormat('pt-BR', { style: 'currency', currency: 'BRL' })
    .format(Number(n) || 0);

  function element(tag, className, value) {
    const el = document.createElement(tag);
    if (className) el.className = className;
    if (value !== undefined) el.textContent = String(value);
    return el;
  }
  function item(message, role) {
    const line = element('div', 'atlas-ai-message ' + role);
    if (role === 'assistant') line.appendChild(element('span', 'atlas-ai-assistant-icon', 'A'));
    const bubble = element('div', 'atlas-ai-bubble');
    bubble.appendChild(element('p', '', message));
    line.appendChild(bubble);
    messages.appendChild(line);
    messages.scrollTop = messages.scrollHeight;
    return bubble;
  }

  const management=window.AtlasManagement?.create({
    item,
    request:async(action,body)=>{
      const response=await fetch('/ChatManagement/'+action,{
        method:'POST',credentials:'same-origin',
        headers:{'Content-Type':'application/json','RequestVerificationToken':token?.value||''},
        body:JSON.stringify(body)
      });
      const data=await response.json();
      return response.ok?data:{error:data.error||'Não foi possível concluir a operação. Confira o lançamento.'};
    }
  });

  // Only the manual uses this renderer; financial bubbles retain item/appendResult.
  // Construct DOM nodes from a trusted structured reply, never from raw HTML.
  function manualText(parent,value) {
    const parts=String(value||'').split(/(\*\*[^*]+\*\*)/g);
    for(const part of parts){
      if(!part)continue;
      if(part.startsWith('**')&&part.endsWith('**'))parent.appendChild(element('strong','',part.slice(2,-2)));
      else parent.appendChild(element('span','',part));
    }
    return parent;
  }
  function appendManual(guidance) {
    const data=guidance.presentation;
    if(!data){item(guidance.answer,'assistant');return;}
    const line=element('div','atlas-ai-message assistant atlas-ai-message-manual');
    const avatar=element('span','atlas-ai-assistant-icon','A');
    avatar.setAttribute('aria-hidden','true');
    line.appendChild(avatar);
    const bubble=element('div','atlas-ai-bubble atlas-manual-reply');
    const heading=element('div','atlas-manual-heading');
    const symbol=element('span','atlas-manual-symbol','✦');
    symbol.setAttribute('aria-hidden','true');
    heading.appendChild(symbol);
    heading.appendChild(element('h3','atlas-manual-title',data.title));
    bubble.appendChild(heading);
    if(data.intro)bubble.appendChild(manualText(element('p','atlas-manual-intro'),data.intro));
    for(const paragraph of data.paragraphs||[])bubble.appendChild(manualText(element('p','atlas-manual-paragraph'),paragraph));
    if(data.steps?.length){
      const list=element('ol','atlas-manual-steps');
      for(const [i,step] of data.steps.entries()){
        const row=element('li','atlas-manual-step');
        const index=element('span','atlas-manual-step-number',i+1);
        index.setAttribute('aria-hidden','true');
        row.appendChild(index);
        row.appendChild(manualText(element('div','atlas-manual-step-text'),step));
        list.appendChild(row);
      }
      bubble.appendChild(list);
    }
    if(data.note?.text){
      const important=data.note.label==='Importante';
      const aside=element('aside','atlas-manual-note'+(important?' atlas-manual-note-important':''));
      const title=element('div','atlas-manual-note-title');
      const icon=element('span','atlas-manual-note-icon',important?'!':'i');
      icon.setAttribute('aria-hidden','true');
      title.appendChild(icon);
      title.appendChild(element('strong','',data.note.label||'Dica'));
      aside.appendChild(title);
      aside.appendChild(manualText(element('p',''),data.note.text));
      bubble.appendChild(aside);
    }
    line.appendChild(bubble);
    messages.appendChild(line);
    messages.scrollTop=messages.scrollHeight;
  }

  // Executive responses stay short. A requested statement is presented as
  // aggregated periods with aligned values; no individual transactions or
  // expandable "Ver detalhes" sections are ever rendered.
  function appendResult(data) {
    const bubble = item(data.answer || 'Não foi possível resumir a consulta.', 'assistant');
    const statement = data.report;
    if (!statement || !Array.isArray(statement.metrics) || !Array.isArray(statement.rows) ||
        !Array.isArray(statement.columns) || statement.columns.length < 2) return;

    bubble.classList.add('atlas-ai-bubble-report');
    bubble.parentElement?.classList.add('atlas-ai-message-report');
    const report = element('section', 'atlas-ai-statement');
    report.setAttribute('aria-label', statement.title || 'Extrato resumido');
    report.setAttribute('aria-live', 'off');

    const heading = element('div', 'atlas-ai-statement-heading');
    heading.appendChild(element('h3', '', statement.title || 'Extrato financeiro'));
    if (statement.subtitle) heading.appendChild(element('span', '', statement.subtitle));
    report.appendChild(heading);

    const metrics = element('div', 'atlas-ai-statement-metrics');
    for (const metric of statement.metrics) {
      const column = element('div', 'atlas-ai-statement-metric');
      column.appendChild(element('span', '', metric.label || 'Total'));
      const formatted = metric.format === 'percent'
        ? new Intl.NumberFormat('pt-BR', { maximumFractionDigits: 1, minimumFractionDigits: 1 })
            .format(Number(metric.value) || 0) + '%'
        : money(metric.value);
      const value = element('strong', '', formatted);
      if (metric.tone === 'positive' || metric.tone === 'negative')
        value.classList.add('atlas-ai-statement-' + metric.tone);
      column.appendChild(value);
      metrics.appendChild(column);
    }
    report.appendChild(metrics);

    if (statement.rows.length) {
      const tableTitle = element('h4', 'atlas-ai-statement-subheading',
        statement.columns[0] === 'Período' ? 'Demonstrativo por período' : 'Resumo');
      report.appendChild(tableTitle);
      const scroll = element('div', 'atlas-ai-statement-scroll');
      scroll.setAttribute('role', 'region');
      scroll.setAttribute('aria-label', 'Valores agregados por período');
      scroll.setAttribute('tabindex', '0');
      const table = element('table', 'atlas-ai-statement-table');
      const thead = element('thead', '');
      const headers = element('tr', '');
      for (const label of statement.columns) {
        const th = element('th', '', label);
        th.scope = 'col';
        headers.appendChild(th);
      }
      thead.appendChild(headers);
      table.appendChild(thead);
      const tbody = element('tbody', '');
      for (const row of statement.rows) {
        const tr = element('tr', '');
        const period = element('th', '', row.label || '—');
        period.scope = 'row';
        tr.appendChild(period);
        for (let i = 0; i < (row.values || []).length; i++) {
          const amount = Number(row.values[i]) || 0;
          const td = element('td', '', money(amount));
          td.dataset.label = statement.columns[i + 1] || 'Valor';
          td.classList.add('atlas-ai-statement-number');
          if (i === row.values.length - 1 && amount < 0 &&
              statement.columns[i + 1] === 'Resultado')
            td.classList.add('atlas-ai-statement-negative');
          tr.appendChild(td);
        }
        tbody.appendChild(tr);
      }
      table.appendChild(tbody);
      scroll.appendChild(table);
      report.appendChild(scroll);
    } else {
      report.appendChild(element('p', 'atlas-ai-statement-empty',
        'Não há movimentos registrados para os períodos consultados.'));
    }
    if (statement.truncated)
      report.appendChild(element('p', 'atlas-ai-statement-notice',
        'Exibindo ' + statement.rows.length + ' de ' + statement.totalPeriods +
        ' períodos. Para visualizar os demais, solicite um intervalo menor.'));
    if (statement.note)
      report.appendChild(element('p', 'atlas-ai-statement-note', statement.note));
    bubble.appendChild(report);
    messages.scrollTop = messages.scrollHeight;
  }
  // Expense writes are an opt-in, explicit-intent workflow. Query responses and
  // their existing report renderer are not changed.
  function isExpenseCreateIntent(value) {
    const n=String(value||'').normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().replace(/\s+/g,' ').trim();
    if(n.endsWith('?')||/\b(?:nao comprei|nao gastei|nao registre|nao lance|se eu|quanto|qual foi|quais|simular|hipoteticamente)\b/.test(n))return false;
    if(/\b(?:nao registre|nao lance|so simulando|por exemplo|quanto eu paguei|se eu comprar|estou pensando em comprar|paguei aquela conta|quitei a despesa cadastrada|dar baixa|marcar como paga|paguei a parcela que estava pendente)\b/.test(n))return false;
    const prefix=n.replace(/^(?:(?:atlas|por favor|pode|poderia|favor|eu|hoje|ontem|anteontem|amanha|agora|acabei de|quero|preciso|vou)\s*[,!]?\s+){0,6}/,'');
    return /^(?:registrar|registre|registra|cadastrar|cadastre|cadastra|lancar|lance|lanca|adicionar|adicione|adiciona|incluir|inclua|inclui|anotar|anote|anota|comprei|gastei|paguei|quitei|desembolsei|adquiri|contratei|abasteci|almocei|jantei|peguei um uber|tive uma despesa|tive um gasto|vou pagar|tenho que pagar|preciso pagar|ficou para pagar)(?![a-z0-9])/.test(prefix) || /^(?:eu\s+)?(?:vou comprar|vou gastar|vou pagar|pagarei|comprarei|gastarei|estou pagando|acabei de pagar|acabei de comprar|tenho uma despesa|tenho uma conta|gasto|pago)\b/.test(n);
  }
  function isIndependentQuery(value) {
    const n=String(value||'').normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().trim();
    return /^(?:(?:atlas|por favor)\s*[,!]?\s+)*(?:bom dia|boa tarde|boa noite|ola|oi|opa|e ai|tudo bem|como vai|quanto|qual|quais|liste|mostre|me mostre|me diga|extrato|saldo|historico|total|comparar|consulte|consultar|relatorio|resultado|resumo)\b/.test(n)||n.endsWith('?');
  }
  const htmlDate = date => date ? String(date).slice(0, 10) : '';
  const formMoney = value => typeof value === 'number' && Number.isFinite(value)
    ? new Intl.NumberFormat('pt-BR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value) : '';
  function parseMoney(value) {
    let input = String(value || '').trim().replace(/\s/g, '').replace(/^R\$/i, '');
    if (!input) return NaN;
    if (!/^\d[\d,.]*$/.test(input)) return NaN;
    if (input.includes(',')) input = input.replace(/\./g, '').replace(',', '.');
    else if (/^\d{1,3}(?:\.\d{3})+$/.test(input)) input = input.replace(/\./g, '');
    if (!/^\d+(?:\.\d{1,2})?$/.test(input)) return NaN;
    const amount = Number(input);
    return Number.isFinite(amount) ? amount : NaN;
  }

  // A single active draft is completed through the conversation; SQL writes still
  // go through the original authenticated ConfirmExpense endpoint.
  let expenseConversation = null;
  const normalizeExpense = t => String(t || '').normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().trim();
  const yesExpense = t => /^(sim|s|confirmo|confirmar|pode registrar|pode salvar|correto|isso|ok|certo)[.!]?$/.test(t);
  const noExpense = t => /^(nao|n|negativo)[.!]?$/.test(t);
  function expenseDate(text,today) {
    const n=normalizeExpense(text);
    const base=new Date(today+'T12:00:00Z');
    const offsets={'hoje':0,'ontem':-1,'anteontem':-2,'amanha':1,'depois de amanha':2};
    if(Object.hasOwn(offsets,n)){base.setUTCDate(base.getUTCDate()+offsets[n]);return base.toISOString().slice(0,10);}
    const m=n.match(/^(?:dia\s+)?(\d{1,2})[\/.-](\d{1,2})(?:[\/.-](\d{2}|\d{4}))?$/);
    if(!m)return null;
    let y=m[3]?Number(m[3]):base.getUTCFullYear();if(y<100)y+=2000;
    const d=new Date(Date.UTC(y,Number(m[2])-1,Number(m[1]),12));
    return y>=2000&&y<=2100&&d.getUTCMonth()===Number(m[2])-1&&d.getUTCDate()===Number(m[1])?d.toISOString().slice(0,10):null;
  }
  async function nextExpense() {
    const c=expenseConversation,d=c.draft;
    const ask=(key,text)=>{c.field=key;item(text,'assistant');};
    if(!d.description || d.description.length<2)return ask('description','O que foi essa despesa?');
    if(!(d.amount>0))return ask('amount','Qual foi o valor em reais?');
    if(!d.referenceDate)return ask('referenceDate','Qual foi a data da despesa?');
    if(!d.category)return ask('category','Qual categoria? '+c.data.categories.join(' · ')+'.');
    if(!d.installments)return ask('installments','Em quantas parcelas?');
    if(!d.paymentMethod)return ask('paymentMethod','Qual foi ou será a forma de pagamento? '+c.data.methods.join(' · ')+'.');
    if(d.paymentMethod==='Crédito'||d.paymentMethod==='Boleto'){d.paid=false;c.paymentKnown=true;}
    if(!c.paymentKnown && c.data.pastPurchase && !c.statusAnswered && c.data.paymentKnown===false){
      // An unknown method was clarified; ask status if the original text did not establish it.
    }
    if(d.isRecurring&&d.installments>1)return ask('schedule','Você quer recorrência mensal ou parcelamento?');
    if(!c.paymentKnown)return ask('paid',d.installments>1?'A primeira parcela já foi paga? As demais serão registradas como pendentes.':'Essa despesa já foi paga?');
    if(d.paymentMethod==='Boleto'&&!d.firstBillDate)return ask('firstBillDate','Qual é a data do primeiro boleto?');
    if((!d.paid||d.installments>1)&&!d.dueDate&&!c.dueAnswered)return ask('dueDate',d.installments>1?'Qual é o vencimento da primeira parcela? As demais serão mensais. Se não houver, diga “sem vencimento”.':'Qual é o vencimento? Se não houver, diga “sem vencimento”.');
    if(d.installments>1&&d.amountBasis==='total'&&Math.abs(d.amount*100/d.installments-Math.round(d.amount*100/d.installments))>0.000001)return ask('amountBasis','O total não divide igualmente em centavos. Informe o valor de cada parcela.');
    if(d.isRecurring&&!d.confirmHistoricalRecurrence&&htmlDate(d.referenceDate).slice(0,7)<c.data.today.slice(0,7))return ask('historical','A recorrência começa em meses anteriores. Confirma criar os lançamentos históricos?');
    c.field='saving';
    try {
      const response=await fetch('/Intelligence/ConfirmExpense',{method:'POST',credentials:'same-origin',headers:{'Content-Type':'application/json','RequestVerificationToken':token?.value||''},body:JSON.stringify(d)});
      const result=await response.json();
      if(response.ok&&(result.registered||result.alreadyRegistered)){
        expenseConversation=null;
        if(result.registered)window.AtlasToast?.show('Despesa registrada com sucesso!','success');
        else window.AtlasToast?.show('Despesa já registrada. Nenhum lançamento duplicado.','success');
        item((result.answer||'Despesa registrada.')+' Categoria: '+d.category+' · '+d.expenseType+' · '+d.paymentMethod+' · '+(d.installments>1?(d.paid?'Primeira parcela paga; demais pendentes':'Parcelas pendentes'):(d.paid?'Pago':'Pendente'))+'.','assistant');
      }else{
        c.field='retry';
        window.AtlasToast?.show(result.error||'Não foi possível registrar a despesa.','error');
        item((result.error||'Não foi possível registrar.')+' Diga “tentar novamente” para repetir a mesma solicitação, ou “cancelar”.','assistant');
      }
    }catch(_){
      c.field='retry';
      window.AtlasToast?.show('Não foi possível verificar a gravação. Confira Despesas.','error');
      item('Não consegui verificar a gravação. Diga “tentar novamente” para repetir a mesma solicitação sem duplicar, ou confira Despesas.','assistant');
    }
  }
  async function beginExpense(data) {
    const d=data.draft;
    for(const k of ['referenceDate','dueDate','firstBillDate'])d[k]=htmlDate(d[k])||null;
    expenseConversation={draft:d,data,paymentKnown:!!data.paymentKnown,dueAnswered:!!d.dueDate,field:null};
    await nextExpense();
  }
  async function replyExpense(text) {
    const c=expenseConversation,d=c.draft,n=normalizeExpense(text);
    if(/^(cancelar|cancela|desistir|descartar)[.!]?$/.test(n)){expenseConversation=null;item('Registro cancelado. Nenhuma despesa foi salva.','assistant');return;}
    switch(c.field){
      case 'description': d.description=text.trim().slice(0,250);break;
      case 'amount': {const v=parseMoney(text.replace(/\s*reais?$/i,''));if(!(v>0)){item('Informe um valor válido, por exemplo 25,90.','assistant');return;}d.amount=v;break;}
      case 'category': {const v=c.data.categories.find(x=>normalizeExpense(x)===n);if(!v){item('Escolha uma categoria existente: '+c.data.categories.join(' · '),'assistant');return;}d.category=v;break;}
      case 'paymentMethod': {const aliases={'pix':'Pix','piks':'Pix','dinheiro':'Dinheiro','em especie':'Dinheiro','debito':'Débito','cartao de debito':'Débito','credito':'Crédito','cartao de credito':'Crédito','transferencia':'Transferência','ted':'Transferência','boleto':'Boleto'};const v=aliases[n]||c.data.methods.find(x=>normalizeExpense(x)===n);if(!v){item('Informe uma forma válida: '+c.data.methods.join(' · '),'assistant');return;}d.paymentMethod=v;if(!c.paymentKnown&&d.installments===1&&c.data.pastPurchase&&!['Crédito','Boleto'].includes(v)&&htmlDate(d.referenceDate)<=c.data.today){d.paid=true;c.paymentKnown=true;}break;}
      case 'paid': if(yesExpense(n)||/^(pago|paga|ja paguei|ja esta paga)$/.test(n))d.paid=true;else if(noExpense(n)||/^(pendente|a pagar|nao paguei)$/.test(n))d.paid=false;else{item('Responda sim, já paga, ou não, pendente.','assistant');return;}c.paymentKnown=true;break;
      case 'schedule': if(n.includes('recorr')){d.isRecurring=true;d.installments=1;d.amountBasis='total';}else if(n.includes('parcel'))d.isRecurring=false;else{item('Responda recorrência ou parcelamento.','assistant');return;}break;
      case 'referenceDate':case 'firstBillDate':case 'dueDate': {if(c.field==='dueDate'&&/^(sem vencimento|nao tem|nenhum)$/.test(n)){c.dueAnswered=true;break;}const v=expenseDate(text,c.data.today);if(!v){item('Informe a data no formato dia/mês/ano, ou hoje/amanhã.','assistant');return;}d[c.field]=v;if(c.field==='firstBillDate'&&!d.dueDate)d.dueDate=v;if(c.field!=='referenceDate')c.dueAnswered=true;break;}
      case 'installments': {const m=n.match(/^(\d{1,3})(?:\s*(?:x|vezes|parcelas))?$/);if(!m||Number(m[1])<1||Number(m[1])>120){item('Informe a quantidade de parcelas, de 1 a 120.','assistant');return;}d.installments=Number(m[1]);break;}
      case 'amountBasis':{const v=parseMoney(text.replace(/\s*reais?$/i,''));if(!(v>0)){item('Informe o valor de cada parcela em reais.','assistant');return;}d.amount=v;d.amountBasis='installment';break;}
      case 'historical':if(yesExpense(n))d.confirmHistoricalRecurrence=true;else if(noExpense(n)){expenseConversation=null;item('Registro cancelado.','assistant');return;}else{item('Confirma a recorrência histórica? Responda sim ou não.','assistant');return;}break;
      case 'retry':
        if(!/^(tentar novamente|repetir|tente novamente)$/.test(n)){item('Diga “tentar novamente” ou “cancelar”.','assistant');return;}
        break;
      case 'saving': return;

    }
    await nextExpense();
  }

  function setBusy(value) {
    busy = value;
    question.disabled = value || chat.dataset.enabled !== 'true';
    submit.disabled = question.disabled;
    status.hidden = !value;
    status.textContent = value ? 'Consultando seus lançamentos...' : '';
  }
  form.addEventListener('submit', async event => {
    event.preventDefault();
    if (busy || chat.dataset.enabled !== 'true') return;
    const text = question.value.trim();
    if (text.length < (expenseConversation || management?.active() ? 1 : 2) || text.length > 1000) return;
    item(text, 'user');
    question.value = '';
    setBusy(true);
    try {
      const creation = isExpenseCreateIntent(text);
      // Help is read-only, does not reset query context or consume a pending draft.
      // A live financial draft keeps its existing routing priority.
      if (!expenseConversation || (!creation && isIndependentQuery(text))) {
        const guidance = window.AtlasManual?.answer(text,window.matchMedia('(max-width:760px)').matches);
        if (guidance) { appendManual(guidance); return; }
      }
      if (expenseConversation && !creation && !isIndependentQuery(text)) { await replyExpense(text); return; }
      if (creation && expenseConversation) {
        item('Existe uma despesa em andamento. Complete os dados ou diga cancelar antes de iniciar outra.','assistant');
        return;
      }
      if(await management?.handle(text,{creation,independent:isIndependentQuery(text),expenseDraft:!!expenseConversation}))return;
      const response = await fetch(creation ? '/Intelligence/PrepareExpense' : '/Intelligence/Ask', {
        method: 'POST',
        credentials: 'same-origin',
        headers: {
          'Content-Type': 'application/json',
          'RequestVerificationToken': token?.value || ''
        },
        body: JSON.stringify(creation ? { text } : { question: text, previousQuery: lastQuery })
      });
      const data = await response.json();
      if (!response.ok || data.error) {
        item(data.error || 'Não foi possível completar a solicitação.', 'assistant');
      } else if (creation && data.draft) {
        await beginExpense(data);
      } else if (data.clarification) {
        item(data.clarification, 'assistant');
      } else {
        appendResult(data);
        if (data.queryState) lastQuery = data.queryState;
      }
    } catch (_) {
      item('Não foi possível acessar o serviço. Confira sua conexão e tente novamente.', 'assistant');
    } finally {
      setBusy(false);
      question.focus();
    }
  });
  question.addEventListener('keydown', event => {
    if (event.key === 'Enter' && !event.shiftKey && !event.isComposing) {
      event.preventDefault();
      if (typeof form.requestSubmit === 'function') form.requestSubmit();
    }
  });
  clear.addEventListener('click', () => {
    lastQuery = null;
    expenseConversation = null;
    management?.reset();
    messages.replaceChildren();
    item('Nova conversa iniciada. O que você deseja analisar?', 'assistant');
    question.value = '';
    question.focus();
  });
})();
