'use strict';
// HTTP and transport doubles; no network. Feed one of acceptance.cjs's synthetic stores and its JSONL.
const assert=require('node:assert/strict'),path=require('node:path'),fs=require('node:fs');
const core=require('../scripts/check_branch_scope.cjs');
const dir=path.resolve(process.argv[2]),data=JSON.parse(fs.readFileSync(process.argv[3],'utf8').split('\n')[0]);
const {D,R,integrated,candidate,rootCommit}=data;
const run=(...a)=>core.git(dir,a).toString().trim();
const H=run('rev-parse',candidate+'^2'),L='levels/Level01',P=core.trustedPolicy();
const eco=P.releases[0].exceptions[0].path;
const approved={sha:R,approved:true,tree:run('rev-parse',R+'^{tree}'),from:D,changes:2,
  exceptions:[{path:eco,commit:R,before:run('rev-parse',D+':'+eco),after:run('rev-parse',R+':'+eco)}]};
Object.assign(P,{main:rootCommit,level03:run('rev-parse',D+'^2'),develop:D,appId:123,live:true,
  repositoryId:101,repository:'example/fixture',releases:[approved]});
const original=core.git;
let transports=0;
core.git=(base,args)=>{
  assert.equal(base,dir);
  assert(args.includes('fetch')&&args.includes('refs/pull/12/merge')&&args.includes('--no-write-fetch-head'));
  transports++;
};
const {poll,fingerprint}=require('../scripts/scope_app.cjs');
core.git=original;
const pr={number:12,mergeable:true,state:'open',head:{repo:{id:101},ref:L,sha:H},
  base:{repo:{id:101},ref:'develop',sha:integrated},merge_commit_sha:candidate};
const branches={main:rootCommit,develop:integrated,'modules/shared':R,[L]:H};
for(const b of P.levels)branches[b]??=b==='levels/Level03'?P.level03:rootCommit;
let posted=[],scenario=0;
global.fetch=async(url,options)=>{
  const start='https://api.github.com/repos/'+P.repository;
  assert(url.startsWith(start));
  const u=url.slice(start.length);
  let result;
  if(!u)result={id:101,full_name:P.repository,visibility:'public'};
  else if(u.startsWith('/branches?'))result=Object.entries(branches).map(([name,sha])=>({name,commit:{sha}}));
  else if(u.startsWith('/pulls?'))result=[pr];
  else if(u==='/pulls/12')result=pr;
  else if(u.startsWith('/git/ref/heads/')){
    const b=u.slice('/git/ref/heads/'.length);
    result={object:{sha:scenario===2&&b==='develop'?D:branches[b]}};
  }else if(u==='/statuses/'+candidate&&options.method==='POST'){
    const body=JSON.parse(options.body);
    posted.push(body);result={id:posted.length,...body};
  }else throw Error('Unexpected operation');
  return {ok:true,headers:new Headers(),json:async()=>result};
};
(async()=>{
  const stamp=fingerprint(),cache=new Map([...P.levels,'modules/shared'].map(b=>[b,branches[b]]));
  for(scenario=0;scenario<3;scenario++){
    await poll(dir,P,'fixture',stamp,cache);
    assert.equal(posted.length,scenario===2?2:1);
    assert.equal(posted.at(-1).state,scenario===2?'failure':'success');
    assert.equal(posted.at(-1).context,P.contexts.develop+'/'+stamp.slice(0,16));
  }
  assert.equal(transports,3);
  console.log(JSON.stringify({fixture:'offline HTTP doubles',passed:3,github:false,
    checks:['current candidate only','duplicate suppressed','base moved before post']}));
})().catch(e=>{console.error(e);process.exitCode=1});
