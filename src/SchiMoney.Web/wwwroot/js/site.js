(() => {
  'use strict';

  // Unified expense category checklist.
  {
    const filter=document.getElementById('expense-category-filter');
    if(filter){
      const all=filter.querySelector('#expense-category-all');
      const summary=filter.querySelector('#expense-category-summary');
      const boxes=Array.from(filter.querySelectorAll('input[name="selectedCategories"]'));
      const sync=()=>{
        const count=boxes.filter(box=>box.checked).length;
        all.checked=boxes.length>0&&count===boxes.length;
        all.indeterminate=count>0&&count<boxes.length;
        all.disabled=boxes.length===0;
        summary.textContent=count===0?'Nenhuma selecionada':count===boxes.length?'Todas selecionadas':count+' selecionada(s)';
      };
      all.addEventListener('change',()=>{boxes.forEach(box=>{box.checked=all.checked;});sync();});
      boxes.forEach(box=>box.addEventListener('change',sync));
      sync();
    }
  }
  // End unified expense category checklist.

  // Friendly financial input on mobile. The server independently validates the
  // same formats with decimal arithmetic before any value is persisted.
  const parseMoneyValue = raw => {
    let value=String(raw??'').replace(/R\$/gi,'').replace(/\s+/g,'');
    if(!value || value.length>35)return Number.NaN;
    let sign='';
    if(value.startsWith('-')||value.startsWith('+')){
      sign=value[0]==='-'?'-':'';
      value=value.slice(1);
    }
    if(/^\d{1,3}(?:\.\d{3})+(?:,\d{1,2})?$/.test(value))
      value=value.replace(/\./g,'').replace(',','.');
    else if(/^\d{1,3}(?:,\d{3})+(?:\.\d{1,2})?$/.test(value))
      value=value.replace(/,/g,'');
    else if(/^\d+(?:[.,]\d{1,2})?$/.test(value))
      value=value.replace(',','.');
    else return Number.NaN;
    const amount=Number(sign+value);
    return Number.isFinite(amount)&&Math.abs(amount)<=999999999999.99?amount:Number.NaN;
  };
  const moneyOrZero=raw=>{
    const amount=parseMoneyValue(raw);
    return Number.isFinite(amount)?Math.max(0,amount):0;
  };
  const displayMoney=new Intl.NumberFormat('pt-BR',{
    minimumFractionDigits:2,maximumFractionDigits:2
  });
  document.querySelectorAll('input[data-money-input]').forEach(field=>{
    field.addEventListener('input',()=>field.setCustomValidity(''));
    field.addEventListener('blur',()=>{
      if(!field.value.trim()){field.setCustomValidity('');return;}
      const amount=parseMoneyValue(field.value);
      if(!Number.isFinite(amount)||amount<=0){
        field.setCustomValidity('Informe um valor maior que zero. Exemplo: 1.250,50.');
        return;
      }
      field.setCustomValidity('');
      field.value=displayMoney.format(amount);
      field.dispatchEvent(new Event('input',{bubbles:true}));
    });
  });

  const sidebar=document.querySelector('#sidebar');
  const menuButton=document.querySelector('#menuButton');
  const backdrop=document.querySelector('#menuBackdrop');
  const toggleMenu=open=>{sidebar?.classList.toggle('open',open);backdrop?.classList.toggle('visible',open)};
  menuButton?.addEventListener('click',()=>toggleMenu(!sidebar.classList.contains('open')));
  backdrop?.addEventListener('click',()=>toggleMenu(false));
  sidebar?.querySelectorAll('a').forEach(a=>a.addEventListener('click',()=>toggleMenu(false)));
  // Mobile: contextual finance help uses the native dialog top layer so it can
  // never be clipped by card edges, scrolling containers or small viewports.
  const helpItems=[...document.querySelectorAll('details.atlas-help')];
  if(helpItems.length && typeof HTMLDialogElement!=='undefined'){
    const mobileHelp=window.matchMedia('(max-width: 760px)');
    const dialog=document.createElement('dialog');
    dialog.className='atlas-help-dialog';
    dialog.setAttribute('aria-labelledby','atlasHelpDialogTitle');
    dialog.setAttribute('aria-describedby','atlasHelpDialogBody');
    const heading=document.createElement('h2');
    heading.id='atlasHelpDialogTitle';
    const body=document.createElement('p');
    body.id='atlasHelpDialogBody';
    const close=document.createElement('button');
    close.type='button';
    close.className='atlas-help-dialog-close';
    close.textContent='Entendi, fechar';
    dialog.append(heading,body,close);
    document.body.appendChild(dialog);
    close.addEventListener('click',()=>dialog.close());
    dialog.addEventListener('click',event=>{
      if(event.target!==dialog)return;
      const box=dialog.getBoundingClientRect();
      if(event.clientX<box.left||event.clientX>box.right||
         event.clientY<box.top||event.clientY>box.bottom)dialog.close();
    });
    helpItems.forEach(details=>{
      const summary=details.querySelector(':scope > summary');
      const explanation=details.querySelector('.atlas-help-panel');
      if(!summary||!explanation)return;
      summary.addEventListener('click',event=>{
        if(!mobileHelp.matches)return;
        event.preventDefault();
        details.open=false;
        heading.textContent=(summary.getAttribute('aria-label')||'Entenda este campo')
          .replace(/^Ajuda:\s*/i,'');
        body.textContent=explanation.textContent.trim();
        if(!dialog.open){
          dialog.showModal();
          close.focus();
        }
      });
    });
    mobileHelp.addEventListener('change',event=>{
      if(!event.matches && dialog.open)dialog.close();
    });
  }
  document.querySelectorAll('form[data-confirm]').forEach(form=>form.addEventListener('submit',e=>{
    if(!window.confirm(form.dataset.confirm))e.preventDefault();
  }));
  const item=document.querySelector('#itemSelect');
  const itemField=document.querySelector('#newItemField');
  const newItem=document.querySelector('#NewItemName');
  function syncItem(){if(!item)return;const open=item.value==='__new__';itemField?.classList.toggle('hidden',!open);if(newItem)newItem.required=open;}
  item?.addEventListener('change',syncItem);syncItem();
  const category=document.querySelector('#categorySelect');
  const categoryField=document.querySelector('#newCategoryField');
  const newCategory=document.querySelector('#NewCategory');
  function syncCategory(){if(!category)return;const open=category.value==='__new__';categoryField?.classList.toggle('hidden',!open);if(newCategory)newCategory.required=open;}
  category?.addEventListener('change',syncCategory);syncCategory();
  // Dashboard six-month chart: independent series, signed net result and proportional rescaling.
  const dashboardChart=document.querySelector('#dashboardFinanceChart');
  if(dashboardChart){
    const checkboxes=[...dashboardChart.querySelectorAll('.dashboard-chart-filters input[type="checkbox"]')];
    const months=[...dashboardChart.querySelectorAll('.dashboard-chart-month')].map(node=>({
      node,
      revenue:Number(node.dataset.revenue)||0,
      expense:Number(node.dataset.expense)||0,
      received:Number(node.dataset.received)||0,
      result:Number(node.dataset.result)||0
    }));
    const currency=new Intl.NumberFormat('pt-BR',{style:'currency',currency:'BRL'});
    const monthsContainer=dashboardChart.querySelector('.dashboard-chart-scroll');
    const empty=dashboardChart.querySelector('.dashboard-chart-empty');
    const note=dashboardChart.querySelector('.dashboard-chart-note');
    function drawDashboard(){
      const active=new Set(checkboxes.filter(box=>box.checked).map(box=>box.value));
      const none=active.size===0;
      if(monthsContainer)monthsContainer.hidden=none;
      empty?.classList.toggle('hidden',!none);
      if(note)note.hidden=none;
      if(none)return;
      const positiveValues=months.flatMap(month=>[0,...[...active].map(key=>Math.max(0,month[key]))]);
      const negativeValues=active.has('result')?months.map(month=>Math.max(0,-month.result)):[];
      const positiveMax=Math.max(1,...positiveValues);
      const negativeMax=Math.max(0,...negativeValues);
      const positiveHeight=negativeMax>0?159:203;
      const negativeHeight=negativeMax>0?44:0;
      dashboardChart.style.setProperty('--dashboard-positive-height',positiveHeight+'px');
      dashboardChart.style.setProperty('--dashboard-negative-height',negativeHeight+'px');
      for(const month of months){
        const data={revenue:month.revenue,received:month.received,expense:month.expense,result:month.result};
        month.node.querySelectorAll('.dashboard-chart-slot').forEach(slot=>{
          const bar=slot.querySelector('.dashboard-chart-bar');
          if(!bar)return;
          const key=bar.dataset.series;
          slot.hidden=!active.has(key);
          if(slot.hidden)return;
          const negative=bar.dataset.sign==='negative';
          const value=negative?Math.max(0,-data[key]):Math.max(0,data[key]);
          const maximum=negative?negativeMax:positiveMax;
          const limit=negative?negativeHeight:positiveHeight;
          bar.hidden=value===0;
          bar.style.height=(value>0 && maximum>0 ? Math.max(2,value/maximum*limit) : 0)+'px';
          bar.title=(key==='revenue'?'Receitas':key==='received'?'Recebido':key==='expense'?'Despesas':'Resultado')+': '+currency.format(data[key]);
          bar.setAttribute('role','img');
          bar.setAttribute('aria-label',month.node.dataset.month+' — '+bar.title);
        });
        const loss=month.node.querySelector('.dashboard-chart-negative');
        if(loss)loss.hidden=negativeHeight===0;
      }
    }
    checkboxes.forEach(input=>input.addEventListener('change',drawDashboard));
    drawDashboard();
  }
  // Month-by-month projection: 3/6/12 months, real dated future commitments.
  const monthlyForecast=document.querySelector('#atlasMonthForecast');
  if(monthlyForecast){
    const buttons=[...monthlyForecast.querySelectorAll('[data-forecast-months]')];
    const columns=[...monthlyForecast.querySelectorAll('[data-forecast-index]')];
    const details=[...monthlyForecast.querySelectorAll('[data-forecast-detail]')];
    const currency=new Intl.NumberFormat('pt-BR',{style:'currency',currency:'BRL'});
    const rows=columns.map(node=>({
      node,index:Number(node.dataset.forecastIndex),
      incoming:Number(node.dataset.forecastIn)||0,outgoing:Number(node.dataset.forecastOut)||0
    }));
    let months=6,selected=null;
    function showMonth(index){
      selected=selected===index?null:index;
      for(const row of rows){
        const expanded=selected===row.index && row.index<months;
        row.node.setAttribute('aria-expanded',String(expanded));
        row.node.classList.toggle('selected',expanded);
      }
      for(const detail of details){
        detail.hidden=Number(detail.dataset.forecastDetail)!==selected || selected>=months;
      }
    }
    function render(){
      monthlyForecast.querySelector('.atlas-month-forecast-chart')?.style.setProperty('--forecast-visible',String(months));
      buttons.forEach(button=>button.setAttribute('aria-pressed',String(Number(button.dataset.forecastMonths)===months)));
      const active=rows.filter(row=>row.index<months);
      const maximum=Math.max(1,...active.flatMap(row=>[row.incoming,row.outgoing]));
      for(const row of rows){
        row.node.hidden=row.index>=months;
        const incomeBar=row.node.querySelector('.forecast-income-bar');
        const expenseBar=row.node.querySelector('.forecast-expense-bar');
        if(incomeBar)incomeBar.style.height=(row.incoming>0?Math.max(3,row.incoming/maximum*100):0)+'%';
        if(expenseBar)expenseBar.style.height=(row.outgoing>0?Math.max(3,row.outgoing/maximum*100):0)+'%';
        row.node.title=row.node.querySelector('.atlas-month-forecast-month')?.textContent+
          ' — Entradas '+currency.format(row.incoming)+'; Saídas '+currency.format(row.outgoing);
      }
      const incoming=active.reduce((sum,row)=>sum+row.incoming,0);
      const outgoing=active.reduce((sum,row)=>sum+row.outgoing,0);
      const set=(id,value)=>{const el=document.getElementById(id);if(el)el.textContent=currency.format(value);};
      set('atlasCashIn',incoming);set('atlasCashOut',outgoing);set('atlasCashNet',incoming-outgoing);
      if(selected!==null && selected>=months)selected=null;
      for(const row of rows){
        row.node.setAttribute('aria-expanded',String(row.index===selected));
        row.node.classList.toggle('selected',row.index===selected);
      }
      details.forEach(detail=>detail.hidden=selected===null||Number(detail.dataset.forecastDetail)!==selected);
    }
    buttons.forEach(button=>button.addEventListener('click',()=>{months=Number(button.dataset.forecastMonths);render();}));
    rows.forEach(row=>row.node.addEventListener('click',()=>showMonth(row.index)));
    render();
  }
  // Reports only: responsive SVG area curves, shared zero baseline and independent flags.
  const performance=document.querySelector('#reportPerformance');
  if(performance){
    const svg=performance.querySelector('#reportAreaSvg');
    const wrapper=performance.querySelector('#reportAreaChart');
    const tooltip=performance.querySelector('#reportAreaTooltip');
    const empty=performance.querySelector('.report-performance-empty');
    const inputs=[...performance.querySelectorAll('.report-performance-flags input[type="checkbox"]')];
    const data=[...performance.querySelectorAll('.report-area-data [data-month]')].map(node=>({
      month:node.dataset.month||'',
      revenue:Number(node.dataset.revenue)||0,
      expense:Number(node.dataset.expense)||0,
      result:Number(node.dataset.result)||0
    }));
    const colors={revenue:'#0e9065',expense:'#90a198',result:'#7152cb',loss:'#c15a69'};
    const labels={revenue:'Receitas',expense:'Despesas',result:'Resultado'};
    const currency=new Intl.NumberFormat('pt-BR',{style:'currency',currency:'BRL'});
    const compact=new Intl.NumberFormat('pt-BR',{notation:'compact',maximumFractionDigits:1});
    const NS='http://www.w3.org/2000/svg';
    const W=960,H=320,L=72,R=20,T=24,B=271;
    const width=W-L-R,height=B-T;
    const x=i=>L+(data.length<=1?width/2:(i*width/(data.length-1)));
    let current=()=>new Set(inputs.filter(input=>input.checked).map(input=>input.value));
    const make=(tag,attrs={},parent=svg)=>{
      const node=document.createElementNS(NS,tag);
      Object.entries(attrs).forEach(([key,value])=>node.setAttribute(key,String(value)));
      parent.appendChild(node);
      return node;
    };
    const label=(x0,y0,message,attrs={})=>{
      const node=make('text',{x:x0,y:y0,...attrs});
      node.textContent=message;
      return node;
    };
    // Bézier segments with horizontal controls avoid oscillation/overshoot.
    const smooth=points=>{
      if(!points.length)return '';
      let d='M '+points[0].x.toFixed(2)+' '+points[0].y.toFixed(2);
      for(let i=1;i<points.length;i++){
        const a=points[i-1],b=points[i],mid=(a.x+b.x)/2;
        d+=' C '+mid.toFixed(2)+' '+a.y.toFixed(2)+' '+mid.toFixed(2)+' '+b.y.toFixed(2)+' '+b.x.toFixed(2)+' '+b.y.toFixed(2);
      }
      return d;
    };
    const addGradient=(defs,id,color,reverse=false)=>{
      const gradient=make('linearGradient',{id,x1:'0',y1:'0',x2:'0',y2:'1'},defs);
      make('stop',{offset:'0%','stop-color':color,'stop-opacity':reverse?'0.04':'0.23'},gradient);
      make('stop',{offset:'100%','stop-color':color,'stop-opacity':reverse?'0.22':'0.015'},gradient);
    };
    const placeTooltip=(index,active)=>{
      if(!tooltip||!data[index])return;
      tooltip.replaceChildren();
      const heading=document.createElement('strong');
      heading.textContent=data[index].month;
      tooltip.appendChild(heading);
      ['revenue','expense','result'].filter(key=>active.has(key)).forEach(key=>{
        const line=document.createElement('div');
        line.className='report-area-tooltip-row';
        const dot=document.createElement('span');
        dot.className='report-area-tooltip-dot';
        dot.style.background=key==='result'&&data[index].result<0?colors.loss:colors[key];
        const name=document.createElement('span');name.textContent=labels[key];
        const amount=document.createElement('b');amount.textContent=currency.format(data[index][key]);
        line.append(dot,name,amount);
        tooltip.appendChild(line);
      });
      tooltip.style.left=Math.min(83,Math.max(17,x(index)/W*100))+'%';
      tooltip.classList.add('visible');
      tooltip.setAttribute('aria-hidden','false');
    };
    function drawPerformance(){
      const isDark=document.documentElement.getAttribute('data-atlas-theme')==='dark';
      Object.assign(colors,isDark?{revenue:'#77b89a',expense:'#d1848c',result:'#b6a5e3',loss:'#d1848c'}:{revenue:'#0e9065',expense:'#90a198',result:'#7152cb',loss:'#c15a69'});
      const axisColor=isDark?'#b3b6bd':'#88998d';
      const gridColor=isDark?'#34363c':'#e7ece8';
      const active=current();
      svg.replaceChildren();
      svg.setAttribute('viewBox','0 0 '+W+' '+H);
      wrapper.hidden=active.size===0;
      empty?.classList.toggle('hidden',active.size!==0);
      if(!active.size||!data.length)return;
      const values=data.flatMap(point=>[0,...[...active].map(key=>point[key])]);
      const high=Math.max(0,...values),low=Math.min(0,...values);
      const ymax=high>0?high*1.12:(low===0?1:0);
      const ymin=low<0?low*1.18:0;
      const range=ymax-ymin||1;
      const y=value=>B-(value-ymin)/range*height;
      const baseline=y(0);
      const defs=make('defs');
      addGradient(defs,'atlasAreaRevenue',colors.revenue);
      addGradient(defs,'atlasAreaExpense',colors.expense);
      addGradient(defs,'atlasAreaResult',colors.result);
      addGradient(defs,'atlasAreaLoss',colors.loss,true);
      const posClip=make('clipPath',{id:'atlasAreaAbove'},defs);
      make('rect',{x:L-5,y:T-4,width:width+10,height:Math.max(0,baseline-T+4)},posClip);
      const negClip=make('clipPath',{id:'atlasAreaBelow'},defs);
      make('rect',{x:L-5,y:baseline,width:width+10,height:Math.max(0,B-baseline+5)},negClip);
      for(let tick=0;tick<=4;tick++){
        const value=ymin+(range*tick/4);
        const py=y(value);
        make('line',{x1:L,y1:py,x2:W-R,y2:py,stroke:gridColor,'stroke-width':'1','stroke-dasharray':'3 5'});
        label(L-12,py+4,compact.format(value),{'text-anchor':'end','font-size':'12',fill:axisColor});
      }
      make('line',{x1:L,y1:baseline,x2:W-R,y2:baseline,stroke:isDark?'#51545b':'#b8c5ba','stroke-width':'1.3'});
      data.forEach((point,i)=>{
        label(x(i),H-18,point.month,{'text-anchor':'middle','font-size':'12',fill:'#88998d'});
      });
      const ordered=['expense','revenue','result'];
      ordered.filter(key=>active.has(key)).forEach(key=>{
        const points=data.map((row,i)=>({x:x(i),y:y(row[key])}));
        const line=smooth(points);
        const baseArea=line+' L '+points[points.length-1].x.toFixed(2)+' '+baseline.toFixed(2)+' L '+points[0].x.toFixed(2)+' '+baseline.toFixed(2)+' Z';
        const draw=(gradient,stroke,clipId)=>{
          const attrs=clipId?{'clip-path':'url(#'+clipId+')'}:{};
          make('path',{d:baseArea,fill:'url(#'+gradient+')',...attrs});
          make('path',{d:line,fill:'none',stroke,'stroke-width':'3','stroke-linecap':'round','stroke-linejoin':'round',...attrs});
        };
        if(key==='result'){
          draw('atlasAreaResult',colors.result,'atlasAreaAbove');
          draw('atlasAreaLoss',colors.loss,'atlasAreaBelow');
        }else draw(key==='revenue'?'atlasAreaRevenue':'atlasAreaExpense',colors[key]);
      });
      // A single focus/hover guide reveals exact values without 36 permanent dots.
      const guide=make('line',{x1:L,y1:T,x2:L,y2:B,stroke:isDark?'#a7a3b0':'#a0b0a5','stroke-width':'1.1','stroke-dasharray':'4 4',visibility:'hidden'});
      const dots={};
      ['revenue','expense','result'].filter(key=>active.has(key)).forEach(key=>{
        dots[key]=make('circle',{cx:L,cy:baseline,r:4,fill:isDark?'#141518':'#fff',stroke:colors[key],'stroke-width':'2.8',visibility:'hidden'});
      });
      function hover(index){
        const i=Math.max(0,Math.min(data.length-1,index));
        const xx=x(i);
        guide.setAttribute('x1',xx);guide.setAttribute('x2',xx);guide.setAttribute('visibility','visible');
        Object.entries(dots).forEach(([key,node])=>{
          node.setAttribute('cx',xx);node.setAttribute('cy',y(data[i][key]));
          node.setAttribute('stroke',key==='result'&&data[i].result<0?colors.loss:colors[key]);
          node.setAttribute('visibility','visible');
        });
        placeTooltip(i,active);
      }
      function hide(){
        guide.setAttribute('visibility','hidden');
        Object.values(dots).forEach(node=>node.setAttribute('visibility','hidden'));
        tooltip?.classList.remove('visible');
        tooltip?.setAttribute('aria-hidden','true');
      }
      svg.onpointermove=event=>{
        const rect=svg.getBoundingClientRect();
        const rawX=(event.clientX-rect.left)/rect.width*W;
        hover(data.length===1?0:Math.round((rawX-L)/width*(data.length-1)));
      };
      svg.onpointerdown=svg.onpointermove;
      svg.onpointerleave=hide;
      data.forEach((point,i)=>{
        const hit=make('circle',{cx:x(i),cy:baseline,r:10,fill:'transparent',tabindex:'0','aria-label':point.month+': '+[...active].map(key=>labels[key]+' '+currency.format(point[key])).join(', ')});
        hit.addEventListener('focus',()=>hover(i));
        hit.addEventListener('blur',hide);
      });
    }
    inputs.forEach(input=>input.addEventListener('change',drawPerformance));
    document.addEventListener('atlas-theme-change',drawPerformance);
    drawPerformance();
  }
  // Category drilldown: fetch only the selected month/category, with no navigation.
  {
    const categoryCard=document.getElementById('atlasV2CategoryMonths');
    const dialog=document.getElementById('atlasCategoryDialog');
    if(categoryCard&&dialog){
      const el=id=>document.getElementById(id);
      const title=el('atlasCategoryDialogTitle'),period=el('atlasCategoryDialogPeriod');
      const status=el('atlasCategoryStatus'),retry=el('atlasCategoryRetry');
      const totalBox=el('atlasCategoryTotalBox'),total=el('atlasCategoryTotal'),count=el('atlasCategoryCount');
      const entries=el('atlasCategoryEntries');
      let active=null,controller=null,version=0;
      const make=(tag,cls,value)=>{
        const node=document.createElement(tag);
        node.className=cls;
        if(value!==undefined)node.textContent=value;
        return node;
      };
      async function load(){
        if(!active||!dialog.open)return;
        controller?.abort();
        controller=new AbortController();
        const id=++version;
        const request=controller;
        const selection=active;
        entries.replaceChildren();totalBox.hidden=true;retry.hidden=true;
        status.hidden=false;status.textContent='Carregando despesas…';
        try{
          const url=new URL(categoryCard.dataset.detailsUrl,window.location.href);
          url.searchParams.set('year',categoryCard.dataset.year);
          url.searchParams.set('month',selection.month);
          url.searchParams.set('category',selection.category);
          const response=await fetch(url,{cache:'no-store',credentials:'same-origin',signal:request.signal,headers:{Accept:'application/json'}});
          if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))throw Error('Unable to load');
          const data=await response.json();
          if(id!==version||!dialog.open)return;
          title.textContent=data.category;
          period.textContent=data.period;
          total.textContent=data.total;
          count.textContent=data.count+(data.count===1?' despesa':' despesas')+' · '+data.percentage+' do total';
          totalBox.hidden=false;
          for(const item of data.entries){
            const row=make('li','atlas-category-entry');
            const info=make('div','atlas-category-entry-info');
            info.appendChild(make('strong','atlas-category-description',item.description));
            info.appendChild(make('span','atlas-category-entry-meta',item.referenceDate+' · '+item.paymentMethod));
            if(item.installment)info.appendChild(make('span','atlas-category-entry-meta',item.installment));
            info.appendChild(make('span','atlas-category-entry-meta','Vencimento: '+(item.dueDate||'Não informado')));
            const value=make('div','atlas-category-entry-value');
            value.appendChild(make('strong','',item.amount));
            value.appendChild(make('span','pill '+(item.paid?'paid':'pending'),item.paid?'Pago':'Pendente'));
            row.appendChild(info);row.appendChild(value);entries.appendChild(row);
          }
          status.hidden=data.entries.length>0;
          status.textContent=data.entries.length?'':'Nenhuma despesa registrada nesta categoria neste mês.';
        }catch(error){
          if(id!==version||!dialog.open||error?.name==='AbortError')return;
          entries.replaceChildren();totalBox.hidden=true;
          status.hidden=false;status.textContent='Não foi possível carregar as despesas. Tente novamente.';
          retry.hidden=false;
        }
      }
      categoryCard.querySelectorAll('.atlas-category-trigger').forEach(button=>{
        button.addEventListener('click',()=>{
          active={category:button.dataset.category,month:button.dataset.month};
          title.textContent=active.category;period.textContent='';
          if(!dialog.open)dialog.showModal();
          dialog.querySelector('.atlas-category-dialog-body').scrollTop=0;
          load();
        });
      });
      retry.addEventListener('click',load);
      el('atlasCategoryClose').addEventListener('click',()=>dialog.close());
      el('atlasCategoryDone').addEventListener('click',()=>dialog.close());
      dialog.addEventListener('close',()=>{
        // The native dialog restores focus and supports Escape.
        // Ignore a delayed close event if another category is already open.
        if(dialog.open)return;
        version++;controller?.abort();controller=null;active=null;
        entries.replaceChildren();totalBox.hidden=true;status.textContent='';retry.hidden=true;
      });
      dialog.addEventListener('click',event=>{
        if(event.target!==dialog)return;
        const r=dialog.getBoundingClientRect();
        if(event.clientX<r.left||event.clientX>r.right||event.clientY<r.top||event.clientY>r.bottom)dialog.close();
      });
    }
  }
  // End category drilldown.

  // Unified overview: one annual visual, with exact month values on click or keyboard.
  // Financial values are calculated by SQL-backed FinanceService, never by this script.
  const annualChart=document.querySelector('#atlasV2AnnualChart');
  if(annualChart){
    const container=document.getElementById('atlasV2AnnualData');
    const year=Number(container?.dataset.year);
    const rows=[...(container?.querySelectorAll('[data-month]')||[])].map(node=>({
      month:Number(node.dataset.month),
      label:node.dataset.label||'',
      revenue:Number(node.dataset.revenue),
      expenses:Number(node.dataset.expenses),
      result:Number(node.dataset.result)
    }));
    const groups=[...annualChart.querySelectorAll('[data-atlas-annual-index]')];
    const currency=new Intl.NumberFormat('pt-BR',{style:'currency',currency:'BRL'});
    const el=id=>document.getElementById(id);
    const label=el('atlasV2SelectedLabel'),revenue=el('atlasV2SelectedRevenue'),
      expenses=el('atlasV2SelectedExpenses'),result=el('atlasV2SelectedResult');
    const revenueLink=el('atlasV2RevenueLink'),expenseLink=el('atlasV2ExpensesLink');
    const categoryMonths=[...(el('atlasV2CategoryMonths')?.querySelectorAll('[data-atlas-category-month]')||[])];
    const updateLink=(node,month)=>{
      if(!node)return;
      const url=new URL(node.href,window.location.href);
      url.searchParams.set('year',String(year));
      url.searchParams.set('month',String(month));
      node.href=url.pathname+url.search;
    };
    function select(index){
      const point=rows[index];
      if(!point)return;
      groups.forEach((node,i)=>{
        const active=i===index;
        node.classList.toggle('is-selected',active);
        node.setAttribute('aria-pressed',String(active));
      });
      if(label)label.textContent=point.label+' de '+year;
      if(revenue)revenue.textContent=currency.format(point.revenue);
      if(expenses)expenses.textContent=currency.format(point.expenses);
      if(result){
        result.textContent=currency.format(point.result);
        result.classList.toggle('atlas-v2-negative',point.result<0);
      }
      updateLink(revenueLink,point.month);
      updateLink(expenseLink,point.month);
      categoryMonths.forEach(node=>{
        node.hidden=Number(node.dataset.atlasCategoryMonth)!==point.month;
      });
    }
    groups.forEach((node,index)=>{
      node.addEventListener('click',()=>select(index));
      node.addEventListener('keydown',event=>{
        if(event.key==='Enter'||event.key===' '){
          event.preventDefault();select(index);
        }
        if(event.key==='ArrowRight'||event.key==='ArrowLeft'){
          event.preventDefault();
          const next=Math.max(0,Math.min(groups.length-1,index+(event.key==='ArrowRight'?1:-1)));
          groups[next]?.focus();select(next);
        }
      });
    });
    select(Math.max(0,Math.min(rows.length-1,Number(container?.dataset.initialIndex)||0)));
  }
  const group=document.querySelector('#installmentGroupForm');
  if(group){
    const number=group.querySelector('#Installments');
    const amount=group.querySelector('#Amount');
    const total=group.querySelector('#installmentPreviewTotal');
    const details=group.querySelector('#installmentPreviewDescription');
    const paidCount=Number(group.dataset.paidCount||0);
    const lastPaid=Number(group.dataset.lastPaid||0);
    const paidTotal=Number(group.dataset.paidTotal||0);
    const currency=new Intl.NumberFormat('pt-BR',{style:'currency',currency:'BRL'});
    function preview(){
      const qty=Math.max(0,Number(number?.value||0));
      const value=Math.max(0,moneyOrZero(amount?.value));
      const pending=Math.max(0,qty-paidCount);
      const sum=paidTotal+pending*value;
      if(total)total.textContent=currency.format(sum);
      if(details)details.textContent=qty<lastPaid
        ?'A quantidade não pode ser inferior à última parcela já paga ('+lastPaid+').'
        :paidCount+' parcela(s) paga(s) preservada(s) + '+pending+' parcela(s) pendente(s) de '+currency.format(value)+'.';
      if(details)details.style.color=qty<lastPaid?'#b44040':'';
    }
    number?.addEventListener('input',preview);
    amount?.addEventListener('input',preview);
    preview();
  }
  // Revenue forecast and receipt status stay independent from accounting competence.
  const revenueReceived=document.querySelector('#revenueReceived');
  if(revenueReceived){
    const expected=document.querySelector('#ExpectedReceiptDate');
    const receivedDate=document.querySelector('#ReceivedDate');
    const recurring=document.querySelector('#IsRecurring');
    function syncRevenue(){
      const received=revenueReceived.value==='true';
      if(expected)expected.required=!received||!!recurring?.checked;
      if(receivedDate){
        if(!received)receivedDate.value='';
        receivedDate.disabled=!received;
        receivedDate.closest('.field')?.classList.toggle('hidden',!received);
      }
    }
    revenueReceived.addEventListener('change',syncRevenue);
    recurring?.addEventListener('change',syncRevenue);
    syncRevenue();
  }
  const expense=document.querySelector('#expenseForm');
  if(expense){
    const payment=document.querySelector('#expensePayment');
    const recurring=document.querySelector('#isRecurring');
    const installments=document.querySelector('#installmentsField');
    const installmentCount=document.querySelector('#Installments');
    const paidLabel=document.querySelector('#expensePaidLabel');
    const paidHelp=document.querySelector('#expensePaidHelp');
    const firstBill=document.querySelector('#billDateField');
    const billDateInput=document.querySelector('#FirstBillDate');
    const paidRow=document.querySelector('#paidRow');
    const paidInput=document.querySelector('#isPaid');
    const amountLabel=document.querySelector('#expenseAmountLabel');
    const amountHelp=document.querySelector('#amountHelp');
    const edit=expense.dataset.edit==='true';
    function syncExpense(){
      const p=payment?.value||'Pix',isRecurring=!!recurring?.checked;
      const showCount=!edit&&!isRecurring;
      if(installmentCount){
        if(isRecurring)installmentCount.value='1';
        installmentCount.disabled=!showCount;
        installmentCount.required=showCount;
      }
      installments?.classList.toggle('hidden',!showCount);
      const multiple=showCount&&Number(installmentCount?.value)>1;
      const isInstallment=showCount&&(multiple||p==='Crédito'||p==='Boleto');
      const showBill=!edit&&p==='Boleto';
      firstBill?.classList.toggle('hidden',!showBill);
      if(billDateInput)billDateInput.required=showBill;
      const future=!edit&&(p==='Crédito'||p==='Boleto');
      paidRow?.classList.toggle('hidden',future);
      if(future&&paidInput)paidInput.checked=false;
      if(paidLabel)paidLabel.textContent=multiple?'Primeira parcela já está paga':'Já está paga';
      if(paidHelp)paidHelp.textContent=multiple?'Marque somente se a primeira parcela já foi paga. As demais serão pendentes.':'Esta despesa será considerada paga nos indicadores. Se ainda não pagou, deixe desmarcado.';
      if(amountLabel)amountLabel.textContent=isRecurring?'Valor mensal':isInstallment?(p==='Boleto'?'Valor do boleto':'Valor da parcela'):'Valor';
      if(amountHelp)amountHelp.textContent=isInstallment?'Informe o valor de cada parcela, não o valor total.':isRecurring?'Este valor será utilizado nas ocorrências mensais.':'Valor desta movimentação.';
    }
    payment?.addEventListener('change',syncExpense);recurring?.addEventListener('change',syncExpense);
    installmentCount?.addEventListener('input',syncExpense);installmentCount?.addEventListener('change',syncExpense);syncExpense();
  }

  // UX: reference dates do not change the deterministic financial posting rules.
  // Month arithmetic clamps the day exactly as RecurringService.OccurrenceDate does.
  const financeDateParts=value=>{
    const match=/^(\d{4})-(\d{2})-(\d{2})$/.exec(value||'');
    if(!match)return null;
    const year=Number(match[1]),month=Number(match[2]),day=Number(match[3]);
    const date=new Date(Date.UTC(year,month-1,day));
    return date.getUTCFullYear()===year&&date.getUTCMonth()+1===month&&date.getUTCDate()===day
      ?{year,month,day}:null;
  };
  const financeIso=(year,month,day)=>String(year).padStart(4,'0')+'-'+
    String(month).padStart(2,'0')+'-'+String(day).padStart(2,'0');
  const financeShiftMonth=(value,offset)=>{
    const date=financeDateParts(value);
    if(!date)return null;
    const first=new Date(Date.UTC(date.year,date.month-1+offset,1));
    const year=first.getUTCFullYear(),month=first.getUTCMonth()+1;
    const last=new Date(Date.UTC(year,month,0)).getUTCDate();
    return financeIso(year,month,Math.min(date.day,last));
  };
  const financeMonthLabel=value=>{
    const date=financeDateParts(value);
    return date?new Date(Date.UTC(date.year,date.month-1,1))
      .toLocaleDateString('pt-BR',{month:'long',year:'numeric',timeZone:'UTC'}):'data inválida';
  };
  const financeFullDate=value=>{
    const date=financeDateParts(value);
    return date?new Date(Date.UTC(date.year,date.month-1,date.day))
      .toLocaleDateString('pt-BR',{day:'2-digit',month:'2-digit',year:'numeric',timeZone:'UTC'}):'—';
  };
  const financeCurrentMonth=()=>{
    const parts=new Intl.DateTimeFormat('en-US',{
      timeZone:'America/Sao_Paulo',year:'numeric',month:'2-digit',day:'2-digit'
    }).formatToParts(new Date());
    const take=key=>parts.find(part=>part.type===key)?.value||'';
    return take('year')+'-'+take('month');
  };
  const financePastMonths=(first,todayMonth)=>{
    const firstMonth=financeDateParts(first);
    const today=financeDateParts(todayMonth+'-01');
    return firstMonth&&today?Math.max(0,(today.year-firstMonth.year)*12+today.month-firstMonth.month):0;
  };
  const financeShowHistorical=(panel,checkbox,enabled)=>{
    panel?.classList.toggle('hidden',!enabled);
    if(checkbox)checkbox.required=enabled;
  };
  const financeListSchedule=(list,first,count,amount,dueDate,label='Lançamento')=>{
    if(!list)return;
    list.replaceChildren();
    const money=new Intl.NumberFormat('pt-BR',{style:'currency',currency:'BRL'});
    for(let index=0;index<count;index++){
      const date=financeShiftMonth(first,index);
      if(!date)break;
      const item=document.createElement('li');
      const due=dueDate?financeShiftMonth(dueDate,index):null;
      item.textContent=label+' '+(index+1)+' · '+financeMonthLabel(date)+
        ' ('+financeFullDate(date)+')'+
        (amount>0?' · '+money.format(amount):'')+
        (due?' · vence '+financeFullDate(due):'');
      list.appendChild(item);
    }
  };
  const expenseReferenceForm=document.querySelector('#expenseForm');
  if(expenseReferenceForm){
    const reference=expenseReferenceForm.querySelector('#ReferenceDate');
    const payment=expenseReferenceForm.querySelector('#expensePayment');
    const recurring=expenseReferenceForm.querySelector('#isRecurring');
    const firstBill=expenseReferenceForm.querySelector('#FirstBillDate');
    const due=expenseReferenceForm.querySelector('#DueDate');
    const installments=expenseReferenceForm.querySelector('#Installments');
    const amount=expenseReferenceForm.querySelector('#Amount');
    const summary=expenseReferenceForm.querySelector('#expenseReferenceSummary');
    const schedule=expenseReferenceForm.querySelector('#expenseScheduleDetails');
    const scheduleList=expenseReferenceForm.querySelector('#expenseScheduleList');
    const consentPanel=expenseReferenceForm.querySelector('#expenseHistoricalConfirmation');
    const consent=expenseReferenceForm.querySelector('#expenseHistoricalConsent');
    const edit=expenseReferenceForm.dataset.edit==='true';
    const existingRecurring=expenseReferenceForm.dataset.existingRecurring==='true';
    const original=expenseReferenceForm.dataset.originalReference||'';
    const scope=expenseReferenceForm.querySelector('#recurringScopeExpense');
    const currentMonth=financeCurrentMonth();
    function updateExpenseReference(){
      const ref=reference?.value||'';
      const method=payment?.value||'Pix';
      const series=!edit&&!!recurring?.checked;
      const qty=Number(installments?.value);
      const installment=!edit&&!series&&(qty>1||method==='Crédito'||method==='Boleto');
      const first=method==='Crédito'&&!edit?financeShiftMonth(ref,1):
        method==='Boleto'&&!edit?(firstBill?.value||''):ref;
      const valid=!!financeDateParts(first);
      const past=series&&valid?financePastMonths(first,currentMonth):0;
      financeShowHistorical(consentPanel,consent,past>0);
      if(schedule){
        schedule.classList.toggle('hidden',!(valid&&(series||installment)));
        const title=schedule.querySelector('summary');
        if(title)title.textContent=series?'Ver os primeiros 12 lançamentos':'Ver calendário completo das parcelas';
      }
      if(!summary)return;
      if(!financeDateParts(ref)){
        summary.textContent='Informe uma data de referência válida.';
        scheduleList?.replaceChildren();return;
      }
      if(!valid){
        summary.textContent='Para Boleto, informe a data do primeiro boleto para visualizar os lançamentos.';
        scheduleList?.replaceChildren();return;
      }
      if(edit){
        const otherMonth=existingRecurring&&ref.slice(0,7)!==original.slice(0,7);
        const future=existingRecurring&&scope?.value==='future'&&ref!==original;
        summary.textContent=otherMonth
          ?'Uma ocorrência mensal só pode mudar de dia dentro do mesmo mês. A série será preservada.'
          :future
            ?'Para mudar a data desta ocorrência, selecione Somente neste mês.'
            :'Esta despesa aparecerá em '+financeMonthLabel(ref)+'. Os demais lançamentos não terão a data alterada.';
        return;
      }
      if(!series&&(!Number.isInteger(qty)||qty<1||qty>120)){
        summary.textContent='Informe entre 1 e 120 parcelas para visualizar o calendário.';
        scheduleList?.replaceChildren();return;
      }
      if(installment){
        const last=financeShiftMonth(first,qty-1);
        summary.textContent=qty+' parcela(s) de '+financeMonthLabel(first)+' a '+
          financeMonthLabel(last)+'. Cada parcela terá o valor informado no campo Valor; o primeiro registro segue a regra da forma de pagamento.';
        financeListSchedule(scheduleList,first,qty,moneyOrZero(amount?.value),due?.value||'','Parcela');
      }else if(series){
        summary.textContent='Primeiro lançamento: '+financeMonthLabel(first)+'. A despesa será repetida mensalmente até ser interrompida.'+
          (past>0?' Atenção: '+past+' mês(es) anterior(es) ao atual poderão ser preenchidos automaticamente ao consultar esses períodos.':'');
        financeListSchedule(scheduleList,first,12,moneyOrZero(amount?.value),null);
      }else{
        summary.textContent='Despesa avulsa: '+financeMonthLabel(ref)+'. O vencimento e a data de pagamento não mudam o mês de referência.';
        scheduleList?.replaceChildren();
      }
    }
    [reference,payment,firstBill,due,installments,amount,recurring,scope]
      .forEach(field=>{field?.addEventListener('input',updateExpenseReference);field?.addEventListener('change',updateExpenseReference);});
    updateExpenseReference();
  }
  const revenueReferenceForm=document.querySelector('#revenueForm');
  if(revenueReferenceForm){
    const reference=revenueReferenceForm.querySelector('#ReferenceDate');
    const recurring=revenueReferenceForm.querySelector('#IsRecurring');
    const summary=revenueReferenceForm.querySelector('#revenueReferenceSummary');
    const schedule=revenueReferenceForm.querySelector('#revenueScheduleDetails');
    const scheduleList=revenueReferenceForm.querySelector('#revenueScheduleList');
    const consentPanel=revenueReferenceForm.querySelector('#revenueHistoricalConfirmation');
    const consent=revenueReferenceForm.querySelector('#revenueHistoricalConsent');
    const edit=revenueReferenceForm.dataset.edit==='true';
    const existingRecurring=revenueReferenceForm.dataset.existingRecurring==='true';
    const original=revenueReferenceForm.dataset.originalReference||'';
    const scope=revenueReferenceForm.querySelector('#recurringScopeRevenue');
    const currentMonth=financeCurrentMonth();
    function updateRevenueReference(){
      const ref=reference?.value||'';
      const valid=!!financeDateParts(ref);
      const series=!edit&&!!recurring?.checked;
      const past=series&&valid?financePastMonths(ref,currentMonth):0;
      financeShowHistorical(consentPanel,consent,past>0);
      if(schedule)schedule.classList.toggle('hidden',!(valid&&series));
      if(!summary)return;
      if(!valid){
        summary.textContent='Selecione uma data de referência válida.';
        scheduleList?.replaceChildren();return;
      }
      if(edit){
        const otherMonth=existingRecurring&&ref.slice(0,7)!==original.slice(0,7);
        const future=existingRecurring&&scope?.value==='future'&&ref!==original;
        summary.textContent=otherMonth
          ?'Uma ocorrência mensal só pode mudar de dia dentro do mesmo mês para preservar a série.'
          :future
            ?'Para mudar a data desta ocorrência, selecione Somente neste mês.'
            :'A receita pertence a '+financeMonthLabel(ref)+'. A data do recebimento permanece separada.';
        return;
      }
      if(series){
        summary.textContent='Primeira receita: '+financeMonthLabel(ref)+'. Serão criadas ocorrências mensais até interromper a repetição.'+
          (past>0?' Atenção: '+past+' mês(es) anterior(es) ao atual poderão ser preenchidos automaticamente ao consultar esses períodos.':'');
        financeListSchedule(scheduleList,ref,12,0,null);
      }else{
        summary.textContent='Esta receita aparecerá em '+financeMonthLabel(ref)+', mesmo que seja recebida em outro mês.';
        scheduleList?.replaceChildren();
      }
    }
    [reference,recurring,scope].forEach(field=>{
      field?.addEventListener('input',updateRevenueReference);
      field?.addEventListener('change',updateRevenueReference);
    });
    updateRevenueReference();
  }
})();