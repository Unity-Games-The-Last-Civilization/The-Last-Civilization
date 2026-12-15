'use strict';
// Node 24, Git 2.55. No dependencies, checkout, hooks, filters or candidate code.
const {spawnSync}=require('node:child_process');
const {createHash}=require('node:crypto');
const path=require('node:path');
const fs=require('node:fs');
const digest=b=>createHash('sha256').update(b).digest('hex');
function guard(ok,why){ if(!ok) throw Error(why); }
const oid=v=>{guard(typeof v==='string' && /^[a-f0-9]{40}$/.test(v)&&!/^0+$/.test(v),'BAD_SHA');return v};
const decode=b=>new TextDecoder('utf-8',{fatal:true,ignoreBOM:true}).decode(b);
const eq=(a,b)=>a?.id===b?.id && a?.mode===b?.mode;
const keys=(...ts)=>new Set(ts.flatMap(t=>Array.from(t.keys())));
const delta=(a,b)=>[...keys(a,b)].filter(f=>!eq(a.get(f),b.get(f)));
const plain=f=>f.endsWith('.meta')?f.slice(0,-5):f;
const txt=/\.(unity|prefab|mat|asset|anim|controller|meta)$/i;
const lfsRE=/^version https:\/\/git-lfs\.github\.com\/spec\/v1\noid sha256:([0-9a-f]{64})\nsize (0|[1-9][0-9]*)\n$/;
function git(dir,args,input){
  const env={...process.env};
  for(const k of Object.keys(env))if(/^GIT_|^TLC_/i.test(k))delete env[k];
  Object.assign(env,{GIT_TERMINAL_PROMPT:'0',GIT_OPTIONAL_LOCKS:'0',GIT_CONFIG_NOSYSTEM:'1',
    GIT_CONFIG_GLOBAL:process.platform==='win32'?'NUL':'/dev/null',GIT_NO_REPLACE_OBJECTS:'1',GIT_NO_LAZY_FETCH:'1'});
  const r=spawnSync('git',['--no-pager','-c','core.hooksPath='+path.join(dir,'__no_hooks__'),'-c','protocol.allow=never',
    '-c','protocol.https.allow=always','-C',dir,...args],{env,input,windowsHide:true,maxBuffer:128*1024*1024,timeout:120000});
  guard(r.status===0,'GIT_INCOMPLETE '+args[0]);
  return r.stdout;
}
function safePath(f){
  guard(f && f===f.normalize('NFC') && !/[\\:\x00-\x1f\x7f<>*?"|\u202a-\u202e\u2066-\u2069]/.test(f)
    && f.split('/').every(s=>s&&!/[ .]$/.test(s)&&!/^(\.git|con|prn|aux|nul|com\d|lpt\d)(\.|$)/i.test(s)),'UNSAFE_PATH '+f);
}
function trustedPolicy(){
  return JSON.parse(fs.readFileSync(path.join(__dirname,'../policies/branch-ownership.json'),'utf8'));
}
function inspect(dir,P){
  guard(P.schema===1 && P.levels.length===8 && P.epoch && P.develop && P.main,'INVALID_POLICY');
  guard(P.releases.every((r,i)=>P.releases.findIndex(x=>x.sha===r.sha)===i),'DUPLICATE_RELEASE');
  const read=(...args)=>decode(git(dir,args)).trimEnd();
  guard(read('rev-parse','--is-shallow-repository')==='false','SHALLOW');
  const trees=new Map(),parentsCache=new Map(),data=new Map(),known=new Set();
  const protectedFiles=new Set([...P.joint,...P.controlled,...P.additionalReview]);
  const shared=f=>P.sharedRoots.some(prefix=>f.startsWith(prefix));
  function parents(h){
    if(!parentsCache.has(h)){
      const fields=read('show','--no-patch','--format=%H %P',oid(h),'--').split(' ');
      guard(fields.shift()===h,'NOT_COMMIT');
      parentsCache.set(h,fields.map(oid));
    }
    return parentsCache.get(h);
  }
  function base(a,b){
    const bases=read('merge-base','--all',oid(a),oid(b)).split('\n');
    guard(bases.length===1,'AMBIGUOUS_BASE');return oid(bases[0]);
  }
  function tree(h){
    if(trees.has(h))return trees.get(h);
    guard(trees.size<512,'HISTORY_LIMIT');
    parents(h);
    const t=new Map(),names=new Map(),raw=decode(git(dir,['ls-tree','-rlz',oid(h),'--']));
    guard(raw.endsWith('\0'),'EMPTY_TREE');
    for(const row of raw.slice(0,-1).split('\0')){
      const m=/^(\d{6}) blob ([0-9a-f]{40}) +(\d+)\t([\s\S]+)$/.exec(row);
      guard(m,'UNSUPPORTED_ENTRY'); const [,mode,id,size,f]=m;
      safePath(f);
      let key='';
      for(const part of f.split('/')){
        key+=(key?'/':'')+part;
        const norm=key.normalize('NFKC').toLowerCase();
        guard(!names.has(norm)||names.get(norm)===key,'CASE_COLLISION '+key);names.set(norm,key);
      }
      guard(!t.has(f),'DUPLICATE_PATH');
      t.set(f,{mode,id,size:Number(size)});
    }
    trees.set(h,t);return t;
  }
  function load(entries){
    const unique=new Map(entries.filter(e=>e&&!data.has(e.id)).map(e=>[e.id,e.size]));
    if(!unique.size)return;
    guard([...unique.values()].reduce((a,b)=>a+b,0)<=100*1024*1024,'CONTENT_LIMIT');
    const buf=git(dir,['cat-file','--batch'],[...unique.keys()].join('\n')+'\n');
    let pos=0;
    for(const [id,size] of unique){
      const end=buf.indexOf(10,pos);
      guard(end>=pos && buf.toString('ascii',pos,end)===id+' blob '+size,'INCOMPLETE_BLOB');
      pos=end+1; const b=buf.subarray(pos,pos+size);
      guard(b.length===size && buf[pos+size]===10,'SHORT_BLOB');pos+=size+1;
      data.set(id,b);
    }
    guard(pos===buf.length,'BATCH_TRAILING_DATA');
  }
  const body=e=>{guard(e,'MISSING_BLOB');load([e]);return data.get(e.id)};
  const guid=e=>{
    const matches=[...decode(body(e)).matchAll(/^guid: *([a-f0-9]{32}) *\r?$/gm)];
    guard(matches.length===1&&!/^0+$/.test(matches[0][1]),'META_GUID');return matches[0][1];
  };
  function unity(a,b,files){
    const assets=files.filter(f=>f.startsWith('Assets/'));
    if(!assets.length)return;
    const entries=[...b].filter(([f])=>f.startsWith('Assets/'));
    load(entries.filter(([f])=>f.endsWith('.meta')).map(([,e])=>e));
    const ids=new Map(),resources=new Map(),removed=new Set();
    for(const [f,e] of entries){
      if(f.endsWith('.meta')){
        const id=guid(e);guard(!ids.has(id),'DUPLICATE_GUID '+f);ids.set(id,f);
      }else if(/\/Resources\//i.test(f)){
        const k=f.split(/\/Resources\//i).at(-1).replace(/\.[^.]+$/,'').toLowerCase();
        guard(!resources.has(k)||(!files.includes(f)&&!files.includes(resources.get(k))),'RESOURCE_COLLISION '+f);
        resources.set(k,f);
      }
    }
    for(const f of assets){
      const file=plain(f),meta=file+'.meta',old=a.get(meta),next=b.get(meta);
      const sub=entries.some(([k])=>k.startsWith(file+'/'));
      if(b.has(file)||sub)guard(next,'MISSING_META '+file);
      if(next){
        guard(b.has(file)||sub,'ORPHAN_META '+meta);
        guard(/^folderAsset: *yes *\r?$/m.test(decode(body(next)))===sub,'META_KIND '+meta);
      }
      if(old&&next)guard(guid(old)===guid(next),'GUID_CHANGED '+file);
      if(old&&!next&&!ids.has(guid(old)))removed.add(guid(old));
      const changed=b.get(f);
      if(!changed)continue;
      if(!a.has(f)){
        for(let d=path.posix.dirname(f);d!=='Assets';d=path.posix.dirname(d))
          guard(b.has(d+'.meta') || [...a.keys()].some(k=>k.startsWith(d+'/')),'DIRECTORY_META '+d);
      }
      if(!a.has(f)&&f.endsWith('.meta')&&b.has(file)&&a.has(file))guard(false,'UNPAIRED_META');
      const tracked=P.lfs.find(x=>x.path===f);
      if(tracked||changed.size<1024){
        const raw=body(changed).toString('latin1');
        if(tracked||raw.startsWith('version https://git-lfs.')){
          const m=lfsRE.exec(raw);
          guard(tracked&&m&&m[0]===raw,'INVALID_LFS '+f);
          guard((tracked.oid===m[1]&&tracked.size===Number(m[2])) ||
            P.lfsReceipts.some(v=>v.path===f&&v.blob===changed.id&&v.oid===m[1]&&v.size===Number(m[2])),'LFS_UNVERIFIED '+f);
        }
      }
      guard(changed.size<100*1024*1024,'LARGE_BLOB '+f);
    }
    if(removed.size){
      const scan=[...b].filter(([f])=>/^(Assets|ProjectSettings)\//.test(f)&&txt.test(f));
      load(scan.map(([,e])=>e));
      for(const [f,e] of scan){
        const bytes=body(e);
        guard(!bytes.includes(0),'OPAQUE_REFERENCES '+f);
        for(const id of removed)guard(!bytes.includes(id),'LIVE_REFERENCE '+f);
      }
    }
  }
  function owned(branch,f){
    const root=P.levelRoot+branch.slice(7)+'/';
    if(!P.levels.includes(branch)||!f.startsWith(root)||protectedFiles.has(f)||protectedFiles.has(plain(f)))return false;
    const part=f.slice(root.length);
    if(part.split('/').some(x=>/^(?:\.|editor(?:\.meta)?$|plugins(?:\.meta)?$|streamingassets(?:\.meta)?$|editor default resources(?:\.meta)?$)/i.test(x)))return false;
    if(/\.(asmdef|asmref|rsp|dll|so|exe|sh|ps1|bat|cmd|js|cjs|yml|yaml|py)(\.|$)/i.test(part))return false;
    const ext=path.posix.extname(plain(f)).slice(1).toLowerCase();
    return (!ext && f.endsWith('.meta'))||P.extensions.includes(ext);
  }
  function validateChange(a,b,f){
    guard((!a.has(f)||a.get(f).mode==='100644')&&(!b.has(f)||b.get(f).mode==='100644'),'FILE_MODE '+f);
  }
  function release(r,depth=0){
    guard(r?.approved===true&&depth<32,'UNAPPROVED_RELEASE');
    if(known.has(r.sha))return;
    if(r.from!==P.develop)release(P.releases.find(x=>x.sha===r.from),depth+1);
    guard(read('rev-parse',oid(r.sha)+'^{tree}')===oid(r.tree)&&base(r.sha,r.from)===r.from,'RELEASE_ID');
    const start=tree(r.from),end=tree(r.sha),net=delta(start,end),seen=new Set();
    guard(net.length===r.changes,'RELEASE_COUNT');
    let cur=r.sha;
    while(cur!==r.from){
      const ps=parents(cur);guard(ps.length===1,'RELEASE_DAG');
      const a=tree(ps[0]),b=tree(cur);
      for(const f of delta(a,b)){
        validateChange(a,b,f);
        if(shared(f))continue;
        const e=r.exceptions.find(v=>v.path===f&&v.commit===cur);
        guard(e && e.before===a.get(f)?.id && e.after===b.get(f)?.id &&
          start.get(f)?.id===e.before && end.get(f)?.id===e.after,'RELEASE_EXCEPTION '+f);
        seen.add(f);
      }
      cur=ps[0];
    }
    guard(seen.size===r.exceptions.length,'UNUSED_EXCEPTION');
    unity(start,end,net);known.add(r.sha);
  }

  // Independent three-way projection. Non-trivial conflicts require a new review.
  function merged(left,right,result){
    const ancestor=base(left,right),z=tree(ancestor),a=tree(left),b=tree(right),t=tree(result);
    for(const f of keys(z,a,b,t)){
      const l=a.get(f),r=b.get(f),o=z.get(f);
      guard(eq(l,r)||eq(l,o)||eq(r,o),'CONFLICT '+f);
      guard(eq(t.get(f),eq(l,o)?r:l),'MERGE_CONTENT '+f);
    }
    unity(a,t,delta(a,t));
    return ancestor;
  }
  // A grant is immutable and confined to one already reviewed transition.
  function grant(branch,h,parent,f,a,b){
    const before=a.get(f)?.id??null,after=b.get(f)?.id??null;
    return f.startsWith('Assets/') && !shared(f) && !P.releases.some(r=>r.exceptions.some(x=>x.path===f)) && P.grants?.some(x=>x.epoch===P.epoch&&x.branch===branch&&
      x.commit===h&&x.parent===parent&&x.path===f&&x.before===before&&x.after===after&&
      typeof x.review==='string'&&x.review.length>0);
  }
  function history(branch,head,used=new Set()){
    guard(P.levels.includes(branch),'UNKNOWN_BRANCH');
    const anchor=branch==='levels/Level03'?P.level03:P.main;
    const done=new Set(),sync=new Set();
    function visit(h,depth=0){
      guard(depth<500,'DEPTH_LIMIT');
      if(h===anchor||done.has(h))return;
      const rel=P.releases.find(x=>x.sha===h);
      if(rel){
        release(rel);
        guard(base(anchor,h)===anchor,'UNRELATED_RELEASE');
        sync.add(h);return;
      }
      guard(h!==P.develop && h!==P.main && h!==P.level03,'UNTRUSTED_BASE');
      const ps=parents(h);
      guard(ps.length===1||ps.length===2,'PARENTS');
      visit(ps[0],depth+1);
      if(ps.length===2){
        visit(ps[1],depth+1);
        merged(ps[0],ps[1],h);
      }else{
        const a=tree(ps[0]),b=tree(h),files=delta(a,b);
        for(const f of files){
          if(!owned(branch,f)){
            guard(grant(branch,h,ps[0],f,a,b),'OUT_OF_SCOPE '+f);
            used.add(f);
          }
          validateChange(a,b,f);
        }
        const adds=files.filter(f=>!a.has(f)),deletes=files.filter(f=>!b.has(f));
        for(const f of adds){
          guard(!deletes.some(x=>x.normalize('NFKC').toLowerCase()===f.normalize('NFKC').toLowerCase()),'CASE_RENAME');
          if(!f.endsWith('.meta')){
            const matches=deletes.filter(x=>eq(a.get(x),b.get(f))&&!x.endsWith('.meta'));
            if(matches.length===1){
              guard(a.has(matches[0]+'.meta')&&b.has(f+'.meta')&&guid(a.get(matches[0]+'.meta'))===guid(b.get(f+'.meta')),'RENAME_GUID');
            }
          }
        }
        unity(a,b,files);
      }
      done.add(h);
    }
    visit(oid(head)); return [...sync];
  }
  function checkPush({branch,head,before}){
    if(before)guard(base(oid(before),head)===before,'NON_FAST_FORWARD');
    if(branch==='modules/shared'){
      release(P.releases.find(x=>x.sha===head));
      return 'APPROVED_SYNC';
    }
    const sync=history(branch,head);
    return sync.length?'APPROVED_SYNC':'LEVEL_ONLY';
  }
  function authority(B){
    const integrated=P.releases.filter(r=>r.approved&&base(r.sha,B)===r.sha);
    const tip=integrated.find(r=>integrated.every(x=>base(x.sha,r.sha)===x.sha));
    guard(tip||!integrated.length,'AMBIGUOUS_AUTHORITY');
    if(tip)release(tip);
    const version=tree(tip?.sha||P.develop),actual=tree(B);
    for(const f of keys(version,actual)){
      if(shared(f)||P.releases.some(r=>r.exceptions.some(x=>x.path===f)))
        guard(eq(version.get(f),actual.get(f)),'BASE_AUTHORITY '+f);
    }
  }
  function checkPR(e){
    const {target,branch,base:B,head:H,candidate:T}=e;
    guard(e.repositoryId===P.repositoryId&&e.headRepoId===P.repositoryId,'SOURCE_REPOSITORY');
    guard(Number.isSafeInteger(e.number)&&e.number>0&&['develop','main'].includes(target),'PR_ID');
    guard(T!==H&&T!==B&&B!==H && parents(oid(T)).join(' ')===oid(B)+' '+oid(H),'STALE_CANDIDATE');
    guard(base(P[target],B)===P[target],'BASE_REWRITTEN');
    if(target==='develop')authority(B);
    else {guard(branch==='develop'&&base(P.develop,H)===P.develop,'RELEASE_SOURCE');authority(H)}
    const a=tree(B),b=tree(T);
    const files=delta(a,b);
    const bound=x=>x.base===B&&x.head===H&&x.number===e.number&&x.tree===read('rev-parse',T+'^{tree}')&&x.epoch===P.epoch;
    if(target==='main'){
      guard(branch==='develop'&&P.promotions.some(bound),'RELEASE_APPROVAL_REQUIRED');
      guard(delta(tree(H),b).length===0,'RELEASE_TREE');
    }else if(branch==='modules/shared'){
      release(P.releases.find(x=>x.sha===H));
      guard(P.integrations?.some(bound),'SHARED_INTEGRATION_APPROVAL_REQUIRED');
      for(const f of files){
        guard(shared(f)||P.releases.some(r=>r.approved&&base(r.sha,H)===r.sha&&r.exceptions.some(x=>x.path===f&&
          x.before===a.get(f)?.id&&x.after===b.get(f)?.id)),'SHARED_SCOPE '+f);
      }
      for(const f of keys(tree(H),b))if(shared(f))guard(eq(tree(H).get(f),b.get(f)),'SHARED_VERSION '+f);
    }else if(branch==='codex/git-security-phase02'){
      const t=P.tickets.find(bound);
      guard(t&&parents(H).join(' ')===B&&t.files.length===files.length&&delta(tree(H),b).length===0,'SECURITY_TICKET');
      for(const f of files)guard((f.startsWith('.github/')||f==='共同專案使用步驟.md')&&
        t.files.some(x=>x.path===f&&x.before===(a.get(f)?.id??null)&&x.after===b.get(f)?.id),'SECURITY_FILE');
    }else{
      const used=new Set(),sync=history(branch,H,used);
      for(const h of sync)guard(base(h,B)===h,'INTEGRATE_SHARED_FIRST '+h);
      for(const f of files)guard(owned(branch,f)||(used.has(f)&&eq(tree(H).get(f),b.get(f))&&
        P.grants.some(x=>x.path===f&&x.branch===branch&&x.epoch===P.epoch&&x.before===(a.get(f)?.id??null)&&
          x.after===(b.get(f)?.id??null)&&base(x.commit,H)===x.commit)),'CANDIDATE_SCOPE '+f);
    }
    for(const f of files)validateChange(a,b,f);
    const ancestor=merged(B,H,T);
    return {context:P.contexts[target],sha:T,base:B,head:H,branch,target,number:e.number,
      ancestor,tree:read('rev-parse',T+'^{tree}'),changes:files.length,policy:digest(JSON.stringify(P))};
  }
  return {tree,base,history,release,checkPush,checkPR};
}
module.exports={inspect,git,guard,oid,trustedPolicy,digest};
if(require.main===module){
  try{
    const [repo,kind,file]=process.argv.slice(2);
    const engine=inspect(path.resolve(repo),trustedPolicy());
    guard(['push','pr'].includes(kind),'USAGE: node check_branch_scope.cjs REPO push|pr event.json');
    const e=JSON.parse(fs.readFileSync(file,'utf8'));
    console.log(JSON.stringify(kind==='push'?engine.checkPush(e):engine.checkPR(e)));
  }catch(err){console.error(JSON.stringify({blocked:err.message}));process.exitCode=1}
}
