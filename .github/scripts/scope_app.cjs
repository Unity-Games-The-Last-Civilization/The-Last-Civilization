'use strict';
// Trusted host only. Does not load files from a PR, run git checkout or follow redirects.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const {git,guard,inspect,oid,digest,trustedPolicy}=require('./check_branch_scope.cjs');
const shaPolicy=p=>digest(JSON.stringify(p));
const encode=x=>Buffer.from(JSON.stringify(x)).toString('base64url');
const log=x=>console.log(JSON.stringify({at:new Date().toISOString(),...x}));
const unique=xs=>[...new Set(xs)];
function fingerprint(){
  return digest(JSON.stringify([digest(fs.readFileSync(__filename)),
    digest(fs.readFileSync(require.resolve('./check_branch_scope.cjs'))),shaPolicy(trustedPolicy())]));
}
function tuple(e){
  return JSON.stringify([e.repositoryId,e.number,e.headRepoId,e.branch,e.target,e.base,e.head,e.candidate,e.ref]);
}
function event(p,repoId,candidate,ref){
  guard(p.state==='open'&&p.base.repo.id===repoId&&p.head.repo?.id===repoId&&
      p.mergeable===true&&Number.isSafeInteger(p.number),'NO_MERGEABLE_PR');
  return {repositoryId:repoId,headRepoId:p.head.repo.id,number:p.number,branch:p.head.ref,
    target:p.base.ref,base:oid(p.base.sha),head:oid(p.head.sha),candidate:oid(candidate||p.merge_commit_sha),ref};
}
function adjudicate(P,e,current,proof,appId){
  // No checks/jobs submitted by other principals are inputs.
  guard(P.live===true && Number.isSafeInteger(P.appId)&&P.appId===appId&&appId>0,'APP_ID');
  guard(tuple(e)===tuple(current)&&proof.base===current.base&&proof.head===current.head&&
    proof.sha===current.candidate&&proof.target===current.target&&proof.branch===current.branch&&
    proof.number===current.number&&proof.context===P.contexts[current.target]&&
    proof.policy===shaPolicy(P),'STALE_PROOF');
  return {sha:proof.sha,context:proof.context,state:'success',description:'Verified '+proof.tree.slice(0,12)+' / '+proof.policy.slice(0,12)};
}
async function request(url,token,post){
  const r=await fetch('https://api.github.com'+url,{redirect:'error',signal:AbortSignal.timeout(20000),
    headers:{Authorization:'Bearer '+token,Accept:'application/vnd.github+json','Content-Type':'application/json',
      'User-Agent':'TLC-scope-verifier'},method:post?'POST':'GET',body:post?JSON.stringify(post):undefined});
  guard(r.ok,'GITHUB_HTTP_'+r.status);
  const data=await r.json();return {data,next:/rel="next"/.test(r.headers.get('link')||'')};
}
async function login(P,key){
  const now=Math.floor(Date.now()/1000);
  const payload=encode({alg:'RS256',typ:'JWT'})+'.'+encode({iat:now-60,exp:now+480,iss:String(P.appId)});
  const jwt=payload+'.'+crypto.sign('RSA-SHA256',Buffer.from(payload),key).toString('base64url');
  const {data:installation}=await request('/repos/'+P.repository+'/installation',jwt);
  guard(installation.app_id===P.appId&&Number.isSafeInteger(installation.id),'INSTALLATION');
  const {data:t}=await request('/app/installations/'+installation.id+'/access_tokens',jwt,
    {repository_ids:[P.repositoryId],permissions:{contents:'read',pull_requests:'read',statuses:'write'}});
  guard(t.token&&t.permissions.statuses==='write'&&t.permissions.contents==='read'&&t.permissions.pull_requests==='read','TOKEN');
  return t.token;
}
async function poll(dir,P,token,stamp,cache){
  const root='/repos/'+P.repository;
  const api=async u=>(await request(root+u,token)).data;
  async function list(url){
    const data=[];
    for(let page=1;page<=20;page++){
      const r=await request(root+url+(url.includes('?')?'&':'?')+'per_page=100&page='+page,token);
      guard(Array.isArray(r.data),'PAGINATION');
      data.push(...r.data);if(!r.next)return data;
    }
    throw Error('PAGINATION_LIMIT');
  }
  const repo=await api('');
  guard(repo.id===P.repositoryId&&repo.full_name===P.repository&&repo.visibility==='public','REPOSITORY');
  const refs=new Map((await list('/branches')).map(b=>[b.name,oid(b.commit.sha)]));
  const prs=(await list('/pulls?state=open')).filter(x=>['develop','main'].includes(x.base.ref));
  const entries=new Map();
  for(const item of prs){
    const n=item.number;
    guard(Number.isSafeInteger(n)&&n>0,'PR_NUMBER');
    const p=await api('/pulls/'+n);
    if(p.state!=='open'||!['develop','main'].includes(p.base.ref)||p.head.repo?.id!==P.repositoryId||
       ![...P.levels,'modules/shared','develop','codex/git-security-phase02'].includes(p.head.ref)){
      log({pr:n,blocked:'UNTRUSTED_SOURCE'});continue;
    }
    if(p.mergeable!==true||!p.merge_commit_sha){
      log({pr:n,blocked:'WAIT_FOR_MERGEABLE_TREE'});continue;
    }
    const add=e=>{
      const k=e.target+'/'+e.candidate;
      if(!entries.has(k))entries.set(k,[]);
      entries.get(k).push(e);
    };
    add(event(p,P.repositoryId,null,'refs/pull/'+n+'/merge'));
    for(const [name,sha] of refs)if(name.startsWith('gh-readonly-queue/'+p.base.ref+'/pr-'+n+'-')&&
        /^gh-readonly-queue\/(main|develop)\/pr-\d+-[a-f0-9]{7,40}$/.test(name))
      add(event(p,P.repositoryId,sha,'refs/heads/'+name));
  }
  const fixed=[...P.levels,'modules/shared','main','develop','codex/git-security-phase02'].filter(b=>refs.has(b));
  const sourceRefs=unique([...fixed.map(b=>'refs/heads/'+b),...[...entries.values()].flat().map(e=>e.ref)]);
  guard(sourceRefs.length<=250&&fixed.includes('main')&&fixed.includes('develop'),'REF_SET');
  // Dedicated bare object store. No remote is configured. Never touches the Unity checkout.
  git(dir,['-c','fetch.fsckObjects=true','fetch','--atomic','--no-tags','--no-write-fetch-head',
    '--no-recurse-submodules','--no-auto-maintenance','https://github.com/'+P.repository+'.git',...sourceRefs]);
  const current=async e=>{
    const p=await api('/pulls/'+e.number);
    const queue=e.ref.startsWith('refs/heads/')?
      (await api('/git/ref/'+e.ref.slice(5))).object.sha:null;
    const v=event(p,P.repositoryId,queue,e.ref);
    guard(refs.get(v.branch)===v.head&&refs.get(v.target)===v.base,'REF_MOVED');
    for(const [branch,id] of [[v.branch,v.head],[v.target,v.base]]){
      const ref=await api('/git/ref/heads/'+branch.split('/').map(encodeURIComponent).join('/'));
      guard(ref.object.sha===id,'LATEST_REF_MISMATCH');
    }
    return v;
  };
  const emit=async decision=>{
    const {sha,state,description}=decision;
    guard(stamp===fingerprint()&&Object.values(P.contexts).includes(decision.context),'RESTART_AND_ROTATE_CONTEXT');
    const context=decision.context+'/'+stamp.slice(0,16);
    const k=context+'/'+oid(sha);
    if(cache.get(k)===state)return;
    const {data:d}=await request(root+'/statuses/'+sha,token,{context,state,description});
    guard(d.state===state&&d.context===context,'UNCONFIRMED_STATUS');cache.set(k,state);
    log({sha,context,state,statusId:d.id});
  };
  for(const group of entries.values()){
    const e=group[0];
    try{
      guard(group.length===1,'AMBIGUOUS_CANDIDATE');
      guard(e.candidate!==e.head&&e.candidate!==e.base,'NOT_TEST_MERGE');
      const proof=inspect(dir,P).checkPR(e);
      guard(e.target!=='main'||refs.get('develop')===e.head,'NOT_DEVELOP_TIP');
      const decision=adjudicate(P,e,await current(e),proof,P.appId);
      await emit(decision);
      log({pr:e.number,proof});
    }catch(err){
      log({pr:e.number,blocked:err.message});
      // Never publish on a PR head or base. Missing candidate status also blocks.
      if(e.candidate!==e.head&&e.candidate!==e.base)
        await emit({sha:e.candidate,context:P.contexts[e.target],state:'failure',
          description:err.message.startsWith('INTEGRATE_SHARED_FIRST')?'Integrate approved shared release into develop first':'Scope check blocked. See trusted operator log.'});
    }
  }
  for(const branch of [...P.levels,'modules/shared']){
    const head=refs.get(branch);
    if(!head){log({branch,blocked:'MISSING_REF'});continue}
    const before=cache.get(branch);
    if(before===head)continue;
    try{
      const result=inspect(dir,P).checkPush({branch,head,before});
      log({branch,head,result});cache.set(branch,head);
    }catch(err){log({branch,head,alert:err.message})}
  }
}
async function main(){
  const P=trustedPolicy(),stamp=fingerprint();
  if(process.argv[2]==='--fingerprint'){console.log(stamp);return}
  guard(process.argv[2]==='--poll'&&P.live===true&&stamp===process.env.TLC_PIN,'NOT_ACTIVATED');
  guard(/^[A-Za-z0-9_-]+\/[A-Za-z0-9_-]+$/.test(P.repository)&&Number.isSafeInteger(P.appId)&&P.appId>0,'APP_CONFIG');
  const dir=path.resolve(process.env.TLC_BARE),file=path.resolve(process.env.TLC_KEY_FILE);
  guard(!file.startsWith(dir+path.sep)&&!file.startsWith(path.resolve(__dirname,'../..')+path.sep),'KEY_LOCATION');
  guard(git(dir,['rev-parse','--is-bare-repository']).toString().trim()==='true' &&
    path.resolve(git(dir,['rev-parse','--absolute-git-dir']).toString().trim())===dir,'BARE_REPO_ONLY');
  const key=crypto.createPrivateKey(fs.readFileSync(file));
  log({stamp,contexts:Object.values(P.contexts).map(c=>c+'/'+stamp.slice(0,16))});
  const cache=new Map();
  let token,renew=0;
  for(;;){
    guard(stamp===fingerprint(),'POLICY_CHANGED');
    try{
      if(Date.now()>=renew){token=await login(P,key);renew=Date.now()+40*60000}
      await poll(dir,P,token,stamp,cache);
    }catch(err){
      log({blocked:/^[A-Z_0-9]+$/.test(err.message)?err.message:'UNAVAILABLE'});
      renew=0;
    }
    await new Promise(resolve=>setTimeout(resolve,90000));
  }
}
module.exports={adjudicate,event,tuple,fingerprint,poll};
if(require.main===module)main().catch(()=>{console.error('Trusted worker unavailable or not activated');process.exitCode=1});
