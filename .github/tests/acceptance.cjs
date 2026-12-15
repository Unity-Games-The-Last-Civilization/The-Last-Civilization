'use strict';
// Offline acceptance: real synthetic Git DAG, no GitHub mutations or network.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {spawnSync}=require('node:child_process');
const {inspect,trustedPolicy,digest}=require('../scripts/check_branch_scope.cjs');
const {event,adjudicate,fingerprint}=require('../scripts/scope_app.cjs');
const root=fs.mkdtempSync(path.join(path.resolve(process.argv[2]),'scope-test-'));
const git=(args,input)=>{
  const env={...process.env,GIT_CONFIG_NOSYSTEM:'1',GIT_CONFIG_GLOBAL:process.platform==='win32'?'NUL':'/dev/null',
    GIT_AUTHOR_NAME:'Fixture',GIT_AUTHOR_EMAIL:'test@example.invalid',GIT_COMMITTER_NAME:'Fixture',
    GIT_COMMITTER_EMAIL:'test@example.invalid',GIT_AUTHOR_DATE:'2001-01-01T00:00:00Z',GIT_COMMITTER_DATE:'2001-01-01T00:00:00Z'};
  for(const k of ['GIT_DIR','GIT_INDEX_FILE','GIT_WORK_TREE','GIT_COMMON_DIR','GIT_OBJECT_DIRECTORY','GIT_ALTERNATE_OBJECT_DIRECTORIES'])delete env[k];
  const r=spawnSync('git',['-C',root,...args],{env,input,encoding:'utf8',windowsHide:true});
  if(r.status!==0)throw Error(r.stderr);return r.stdout.trim();
};
git(['init','--bare','--object-format=sha1','.']);
const blobs=new Map(),commits=new Map(),trees=new Map();
const put=v=>{if(!blobs.has(v))blobs.set(v,git(['hash-object','-w','--stdin'],v));return blobs.get(v)};
let seq=0;
function commit(ps,changes,label){
  const files=new Map(commits.get(ps[0])||[]);
  for(const [f,v] of Object.entries(changes)){
    if(v===null)files.delete(f);else files.set(f,Array.isArray(v)?v:['100644',put(v)]);
  }
  git(['read-tree','--empty']);
  git(['update-index','-z','--index-info'],[...files].map(([f,[mode,id]])=>mode+' '+id+'\t'+f+'\0').join(''));
  const t=git(['write-tree']);
  const actual=git(['ls-tree','-rz','--name-only',t]).split('\0').filter(Boolean).sort();
  assert.deepEqual(actual,[...files.keys()].sort(),'synthetic fixture did not retain its exact paths');
  const h=git(['commit-tree',t,...ps.flatMap(x=>['-p',x]),'-m',label||'Reviewed '+(++seq)]);
  commits.set(h,files);trees.set(h,t);return h;
}
const meta=n=>'fileFormatVersion: 2\nguid: '+String(n).padStart(32,'0')+'\n';
const pair=(f,v,n)=>({[f]:v,[f+'.meta']:meta(n)});
const P=trustedPolicy(),L='levels/Level01',A=P.levelRoot+'Level01/',B=P.levelRoot+'Level02/';
const own=A+'Play.cs',other=B+'Other.cs',controlled=P.joint[0],eco=P.releases[0].exceptions[0].path;
const shared=P.sharedRoots[0]+'Menu.cs',stage=A+'Stage.unity',asset=A+'Image.png',extra=A+'New.png';
const fixed=P.joint.find(f=>f.endsWith('.mat')),lfs=P.lfs[0].path;
const pointer=(hash,n)=>'version https://git-lfs.github.com/spec/v1\noid sha256:'+hash+'\nsize '+n+'\n';
const rootCommit=commit([],{...pair(own,'play',1),...pair(other,'other',2),...pair(eco,'old',3),
  ...pair(controlled,'font',4),...pair(shared,'shared0',5),...pair(stage,'scene',6),
  ...pair(asset,'png',7),...pair(fixed,'material',8),...pair(lfs,pointer(P.lfs[0].oid,P.lfs[0].size),9),
  'Packages/manifest.json':'{}','ProjectSettings/TagManager.asset':'layer0','.gitattributes':'x',
  '.github/scripts/check_branch_scope.cjs':'trusted'});
const l3=commit([rootCommit],{[eco]:'d'}),D=commit([rootCommit,l3],{[eco]:'d'});
const relDiff={[shared]:'shared1',[eco]:'reset'};
const R=commit([D],relDiff);
const rel={approved:true,sha:R,tree:trees.get(R),from:D,changes:2,exceptions:[{path:eco,commit:R,before:put('d'),after:put('reset')}]};
Object.assign(P,{repositoryId:101,repository:'example/fixture',main:rootCommit,develop:D,level03:l3,releases:[rel],live:true,appId:1201,grants:[],tickets:[],promotions:[]});
const E=inspect(root,P);
const head=commit([rootCommit],{[own]:'my change'}),sync=commit([head,R],relDiff),integrated=commit([D,R],relDiff);
const candidate=commit([integrated,sync],{[own]:'my change'});
const pr=(base,head,candidate,branch=L,target='develop')=>({number:12,repositoryId:101,headRepoId:101,target,branch,base,head,candidate,ref:'refs/pull/12/merge'});
const good=pr(integrated,sync,candidate);
const resolve=(H,b=L)=>E.checkPush({branch:b,head:H});
const ok=(name,f)=>test(name,f,null);
const bad=(name,pattern,f)=>test(name,f,pattern);
const rows=[];
function test(name,f,pattern){
  let found,detail;
  try{detail=f()}catch(err){found=err.message}
  const pass=pattern?!!found&&pattern.test(found):!found;
  const row={name,pass,expected:pattern?.source||'allow',actual:found||detail||'allow'};
  rows.push(row);console.log(JSON.stringify(row));
}
console.log(JSON.stringify({node:process.version,git:git(['--version']),source:fingerprint(),rootCommit,D,R,integrated,candidate}));
if(process.argv.includes('--smoke')){
  assert.equal(resolve(head),'LEVEL_ONLY');
  assert.equal(E.checkPR(good).changes,1);
  console.log('SMOKE ONLY');process.exit(0);
}
{
  const e=pr(D,R,integrated,'modules/shared');
  const ticket={number:e.number,base:D,head:R,tree:trees.get(integrated),epoch:P.epoch};
  const authorized=inspect(root,{...P,integrations:[ticket]});
  bad('19 sync only is not integration',/SHARED_INTEGRATION_APPROVAL_REQUIRED/,()=>E.checkPR(e));
  ok('19 inherited audited changes',()=>authorized.checkPR(e));
  bad('19 different PR',/SHARED_INTEGRATION_APPROVAL_REQUIRED/,()=>authorized.checkPR({...e,number:25}));
  bad('19 different tree',/SHARED_INTEGRATION_APPROVAL_REQUIRED/,()=>authorized.checkPR({...e,candidate:commit([D,R],{...relDiff,[own]:'changed'})}));
  ok('19 sync without integration',()=>resolve(sync));
  bad('19 sync pending develop',/INTEGRATE_SHARED_FIRST/,()=>E.checkPR(pr(D,sync,commit([D,sync],{...relDiff,[own]:'my change'}))));
}
if(!process.argv.includes('--integration-only')){
if(!process.argv.includes('--paths-only')){
ok('01 own edit',()=>resolve(head));
ok('01 new asset + meta',()=>resolve(commit([head],pair(extra,'new',31))));
ok('02 remove pair',()=>resolve(commit([head],{[asset]:null,[asset+'.meta']:null})));
ok('02 move paired asset',()=>resolve(commit([head],{[asset]:null,[asset+'.meta']:null,...pair(extra,'png',7)})));
ok('03 release merge before develop',()=>resolve(sync));
ok('03 candidate after integration',()=>E.checkPR(good));
ok('04 fast-forward',()=>E.checkPush({branch:L,before:rootCommit,head:R}));
ok('05 lawful old version preserved',()=>E.checkPR(pr(integrated,head,commit([integrated,head],{[own]:'my change'}))));
bad('06 rollback',/CANDIDATE_SCOPE/,()=>E.checkPR(pr(integrated,head,commit([integrated,head],{[shared]:'shared0'}))));
for(const [name,change] of [
  ['07 shared edit',{[shared]:'unauthorized'}],['08 other edit',{[other]:'x'}],['08 deletion',{[other]:null}],
  ['09 other add',{[B+'new.png']:'x'}],['09 unclassified',{'Unknown/new.txt':'x'}],
  ['10 rename across ownership',{[asset]:null,[B+'moved.png']:'png'}],
  ['11 other importer',{[other+'.meta']:meta(2)+'importer: new'}],
  ['13 project',{'ProjectSettings/TagManager.asset':'new'}],['14 packages',{'Packages/manifest.json':'new'}],
  ['14 lock',{'Packages/packages-lock.json':'new'}],['15 script',{'.github/scripts/check_branch_scope.cjs':'changed'}],
  ['15 workflow',{'.github/workflows/test.yml':'changed'}],['15 policy',{'.github/policies/branch-ownership.json':'changed'}],
  ['15 CODEOWNERS',{'.github/CODEOWNERS':'changed'}],['15 attributes',{'.gitattributes':'changed'}],
  ['15 nested config',{[A+'.gitattributes']:'changed'}],['35 joint font',{[controlled]:'edited'}],
  ['35 joint material',{[fixed]:'edited'}],['35 editor scripts',{[A+'Editor/Make.cs']:'edited'}],
  ['35 adapter',{[B+'Scripts/Level02ModuleAdapter.cs']:'edited'}],['35 asmdef',{[A+'Code.asmdef']:'{}'}],
  ['35 old exemption',{[P.additionalReview[0]]:'changed'}],
  ['35 Eco is not a blanket exception',{[eco]:'changed'}],
])bad(name,/OUT_OF_SCOPE/,()=>resolve(commit([head],change)));
bad('10 case move',/CASE_RENAME/,()=>resolve(commit([head],{[asset]:null,[asset+'.meta']:null,...pair(A+'image.png','png',7)})));
bad('11 lose meta',/MISSING_META/,()=>resolve(commit([head],{[asset+'.meta']:null})));
bad('11 orphan meta',/ORPHAN_META/,()=>resolve(commit([head],{[asset]:null})));
bad('12 duplicate',/DUPLICATE_GUID/,()=>resolve(commit([head],pair(extra,'x',1))));
bad('12 guid rewrite',/GUID_CHANGED/,()=>resolve(commit([head],{[own+'.meta']:meta(22)})));
bad('12 used asset',/LIVE_REFERENCE/,()=>resolve(commit([head],{[asset]:null,[asset+'.meta']:null,[stage]:'guid: '+String(7).padStart(32,'0')})));
bad('16 extra merge edit',/MERGE_CONTENT/,()=>resolve(commit([head,R],{...relDiff,[shared]:'wrong'})));
const dirty=commit([head],{[other]:'x'},'Approved official release');
bad('17 hidden side commit',/OUT_OF_SCOPE/,()=>resolve(commit([dirty,R],{...relDiff,[other]:'other'})));
bad('17 undone edit',/OUT_OF_SCOPE/,()=>resolve(commit([dirty],{[other]:'other'})));
bad('18 unpublished version',/UNAPPROVED_RELEASE/,()=>inspect(root,{...P,releases:[{...rel,approved:false}]}).checkPush({branch:L,head:R}));
bad('18 same-name fork',/SOURCE_REPOSITORY/,()=>E.checkPR({...good,headRepoId:2}));
bad('18 extra parent',/PARENTS/,()=>resolve(commit([head,R,D],relDiff)));

bad('20 integrate shared first',/INTEGRATE_SHARED_FIRST/,()=>E.checkPR(pr(D,sync,commit([D,sync],{...relDiff,[own]:'my change'}))));
bad('20 unapproved exception',/RELEASE_EXCEPTION/,()=>inspect(root,{...P,releases:[{...rel,exceptions:[]}]}).release({...rel,exceptions:[]}));
const grantHead=commit([head],{[fixed]:'reviewed'});
const grant={epoch:P.epoch,review:'fixture-21',branch:L,commit:grantHead,parent:head,path:fixed,before:put('material'),after:put('reviewed')};
const exact=inspect(root,{...P,grants:[grant]});
ok('21 one precise joint edit',()=>exact.checkPR(pr(D,grantHead,commit([D,grantHead],{[own]:'my change',[fixed]:'reviewed'}))));
bad('21 reuse grant',/OUT_OF_SCOPE/,()=>exact.checkPush({branch:L,head:commit([head],{[fixed]:'reviewed'})}));
const nextPointer=pointer('e'.repeat(64),1024),lp=commit([rootCommit],{[lfs]:nextPointer});
const receipt={path:lfs,blob:put(nextPointer),oid:'e'.repeat(64),size:1024};
const lfsTest=(h,receipts=[])=>inspect(root,{...P,lfsReceipts:receipts,
  grants:[{...grant,branch:'levels/Level04',parent:rootCommit,commit:h,path:lfs,before:commits.get(rootCommit).get(lfs)[1],after:commits.get(h).get(lfs)[1]}]}).checkPush({branch:'levels/Level04',head:h});
ok('22 trusted receipt (synthetic)',()=>lfsTest(lp,[receipt]));
bad('22 missing receipt',/LFS_UNVERIFIED/,()=>lfsTest(lp));
bad('22 mismatch',/LFS_UNVERIFIED/,()=>lfsTest(lp,[{...receipt,size:1000}]));
bad('22 normal blob as pointer',/INVALID_LFS/,()=>lfsTest(commit([rootCommit],{[lfs]:'image'})));
bad('23 symlink',/FILE_MODE/,()=>resolve(commit([head],{[own]:['120000',put('elsewhere')]})));
bad('23 executable',/FILE_MODE/,()=>resolve(commit([head],{[own]:['100755',put('x')]})));
bad('23 collision',/CASE_COLLISION/,()=>resolve(commit([head],pair(A+'image.png','x',34))));
const proof=E.checkPR(good);
const fake={...good,status:'success',name:proof.context,actor:'admin'};
ok('24 trusted decision',()=>adjudicate(P,good,good,proof,P.appId));
bad('24 same context other issuer',/APP_ID/,()=>adjudicate(P,good,fake,proof,46));
bad('25 missing candidate',/BAD_SHA/,()=>E.checkPR({...good,candidate:null}));
bad('25 absent worker',/APP_ID/,()=>adjudicate({...P,live:false},good,good,proof,P.appId));
for(const state of ['success','skipped','neutral','pending','failure']){
  bad('26 untrusted status ignored '+state,/STALE_PROOF/,()=>adjudicate(P,good,good,{context:proof.context,state},P.appId));
}
for(const [k,v] of Object.entries({head:head,base:D,candidate:R,target:'main',branch:'levels/Level02',number:13})){
  bad('27 stale '+k,/STALE_PROOF/,()=>adjudicate(P,good,{...good,[k]:v},proof,P.appId));
}
bad('28 policy update',/STALE_PROOF/,()=>adjudicate({...P,epoch:'next'},good,good,proof,P.appId));
bad('28 release update',/STALE_PROOF/,()=>adjudicate({...P,releases:[]},good,good,proof,P.appId));
bad('29 old test merge',/STALE_CANDIDATE/,()=>E.checkPR({...good,base:D}));
const wrong=commit([integrated],{[shared]:'regressed'});
bad('29 bad integrated version',/BASE_AUTHORITY/,()=>E.checkPR(pr(wrong,head,commit([wrong,head],{[own]:'my change'}))));
bad('30 conflicts',/NO_MERGEABLE_PR/,()=>event({state:'open',base:{repo:{id:101}},head:{repo:{id:101}},mergeable:false},101));
bad('30 missing object',/GIT_INCOMPLETE/,()=>resolve('b'.repeat(40)));
bad('31 non-fast-forward',/NON_FAST_FORWARD/,()=>E.checkPush({branch:L,before:head,head:rootCommit}));
ok('31 delivery repeated',()=>resolve(sync));
ok('32 leader eligible content only',()=>E.checkPR({...good,actor:'leader'}));
bad('32 no actor override',/OUT_OF_SCOPE/,()=>E.checkPR({...pr(D,dirty,commit([D,dirty],{[other]:'x'})),actor:'leader'}));
bad('33 wrong shared head',/UNAPPROVED_RELEASE/,()=>E.checkPR(pr(D,head,commit([D,head],{[own]:'my change'}),'modules/shared')));
const release=commit([rootCommit,integrated],relDiff);
const main=pr(rootCommit,integrated,release,'develop','main');
const promo={base:rootCommit,head:integrated,tree:trees.get(release),number:12,epoch:P.epoch};
ok('34 pinned main',()=>inspect(root,{...P,promotions:[promo]}).checkPR(main));
bad('34 missing promotion',/RELEASE_APPROVAL_REQUIRED/,()=>E.checkPR(main));
bad('34 wrong route',/RELEASE_SOURCE/,()=>E.checkPR({...main,branch:L}));
}
function pathFixture(name){
  // Build raw trees so a Windows index cannot silently omit the invalid entry.
  let id=put('data'),mode='100644 blob';
  const parts=(A+name).split('/').reverse();
  for(const part of parts){
    id=git(['mktree','-z'],mode+' '+id+'\t'+part+'\0');
    mode='040000 tree';
  }
  const raw=git(['ls-tree','-rz','--name-only',id]);
  assert.equal(raw,A+name+'\0','unsafe path absent from tree');
  return git(['commit-tree',id,'-p',head,'-m','path fixture']);
}
for(const name of ['strange\n.cs','odd\t.cs','bad\u202e.cs']){
  const h=pathFixture(name);
  bad('36 unsafe name '+JSON.stringify(name),/UNSAFE_PATH/,()=>resolve(h));
}
ok('36 valid UTF-8 control',()=>resolve(commit([head],pair(A+'場景.png','new png',79))));
{
const proof=E.checkPR(good);
const queue=commit([integrated,sync],{[own]:'my change'});
ok('37 different queue SHA validated',()=>E.checkPR({...good,candidate:queue}));
bad('37 no reuse for queue',/STALE_PROOF/,()=>adjudicate(P,good,{...good,candidate:queue},proof,P.appId));
ok('38 same tree distinct commits',()=>{assert.notEqual(D,l3);assert.equal(trees.get(D),trees.get(l3));return resolve(l3,'levels/Level03')});
const script='.github/scripts/check_branch_scope.cjs';
const update=commit([D],{[script]:'next'}),admin=pr(D,update,commit([D,update],{[script]:'next'}),'codex/git-security-phase02');
const ticket={number:12,epoch:P.epoch,base:D,head:update,tree:trees.get(update),files:[{path:script,before:put('trusted'),after:put('next')}]};
ok('39 previous policy signed-off change',()=>inspect(root,{...P,tickets:[ticket]}).checkPR(admin));
bad('39 self-approval',/SECURITY_TICKET/,()=>E.checkPR(admin));
bad('40 unrelated history',/PARENTS/,()=>resolve(commit([],{[own]:'x'})));
bad('40 copied release',/OUT_OF_SCOPE/,()=>resolve(commit([rootCommit],relDiff)));
}
}
const summary={suite:'isolated git / local decision only',total:rows.length,passed:rows.filter(x=>x.pass).length,
  failed:rows.filter(x=>!x.pass).map(x=>x.name),platform:false,unity:false};
console.log(JSON.stringify(summary));process.exitCode=summary.failed.length?1:0;
