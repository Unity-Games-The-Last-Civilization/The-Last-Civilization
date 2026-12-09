using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace C3TreasurePuzzle
{
    [Serializable]
    public sealed class C3RawCheckpoint
    {
        public string id;
        public int kind, slot;
        public C3MaterialState stage;
        public float distance;
    }

    public sealed partial class C3RecyclingLine
    {
        private void CaptureActiveRun(SDGC3ProductionCheckpointR1 data)
        {
            data.schema=2;
            data.releaseClock=official.ReleaseClock;
            data.pressElapsed=work.Select(m=>m.Processing ? m.Elapsed : 0f).ToArray();
            data.activeRaw=records.Select(r=>new C3RawCheckpoint {
                id=r.MaterialId,kind=(int)r.MaterialType,slot=r.Slot,stage=r.State,distance=r.Distance
            }).ToArray();
        }

        private static bool NonNegativeFinite(float value) => value>=0f && !float.IsInfinity(value);

        private static bool ValidActiveRun(SDGC3ProductionCheckpointR1 data,
            Dictionary<string,SDGC3SavedMaterialR1> receipts)
        {
            if (!data.supplied || data.simulationMask!=7 || data.activeRaw==null || data.activeRaw.Length!=9 ||
                data.pressElapsed==null || data.pressElapsed.Length!=3 || !NonNegativeFinite(data.releaseClock))
                return false;
            var slots=new HashSet<int>();
            var pressing=new int[3];
            for (int i=0;i<data.activeRaw.Length;i++)
            {
                var raw=data.activeRaw[i];
                var kind=i%3==0 ? EcoRecycleCargo.Kind.Plastic : i%3==1 ? EcoRecycleCargo.Kind.Metal : EcoRecycleCargo.Kind.Paper;
                if (raw==null || raw.id!="DEMO-"+data.runId+"-"+i || raw.kind!=(int)kind ||
                    raw.stage<C3MaterialState.Spawned || raw.stage>C3MaterialState.Collected ||
                    !NonNegativeFinite(raw.distance)) return false;
                int lane=MachineIndex(kind);
                if (raw.stage<C3MaterialState.Diverting)
                {
                    if (raw.slot!=-1) return false;
                }
                else if (raw.slot<0 || raw.slot>=UnitsPerBale || !slots.Add(lane*UnitsPerBale+raw.slot)) return false;
                if (raw.stage==C3MaterialState.Processing) pressing[lane]++;
                bool committed=raw.stage>=C3MaterialState.OutputReady;
                if (receipts.TryGetValue(raw.id,out var receipt)!=committed ||
                    (committed && (receipt.kind!=raw.kind || receipt.batchId!=data.runId+"/"+lane+"/0"))) return false;
            }
            for (int lane=0;lane<3;lane++)
            {
                float elapsed=data.pressElapsed[lane];
                if (!NonNegativeFinite(elapsed) || elapsed>ProcessingSeconds ||
                    (pressing[lane]==0 ? elapsed!=0 : pressing[lane]!=UnitsPerBale)) return false;
            }
            if (data.activeRaw.Count(r=>r.stage>=C3MaterialState.OutputReady)!=receipts.Count) return false;
            foreach (var batch in data.batches)
            {
                if (!NonNegativeFinite(batch.travel)) return false;
                var source=data.activeRaw.Where(r=>r.kind==batch.kind).OrderBy(r=>r.slot).ToArray();
                if (source.Length!=UnitsPerBale || source[0].stage<C3MaterialState.OutputReady ||
                    source.Any(r=>r.stage!=source[0].stage) ||
                    !source.Select(r=>r.id).SequenceEqual(batch.sourceIds)) return false;
            }
            return true;
        }

        private void RestoreActiveRun(SDGC3ProductionCheckpointR1 data)
        {
            // Rebuild the conveyor paths from scene geometry. Receipts were restored by
            // the save system. No transaction, completion event or reward is replayed.
            supplied=true;
            official.ElapsedSeconds=data.elapsedSeconds;
            official.ReleaseClock=data.releaseClock;
            official.ReceiptsCommitted=data.receiptsCommitted;
            lastCompleted=(EcoRecycleCargo.Kind)data.lastCompletedKind;
            foreach (var raw in data.activeRaw)
            {
                CreateCargo(official,raw.id,(EcoRecycleCargo.Kind)raw.kind);
                var r=records[records.Count-1];
                r.State=raw.stage; r.Slot=raw.slot; r.Distance=raw.distance;
                for (int stage=1;stage<=(int)raw.stage;stage++) r.History.Add((C3MaterialState)stage);
                if (raw.stage>=C3MaterialState.OutputReady)
                {
                    r.Counted=r.ProcessingComplete=r.ProductCreated=r.Cargo.processed=true;
                    r.BatchId=runId+"/"+r.TargetMachine+"/0";
                    continue;
                }
                if (raw.stage==C3MaterialState.Spawned) continue;
                var machine=work[r.TargetMachine];
                if (raw.slot>=0)
                {
                    SetDiversionPath(r,raw.slot);
                    machine.Slots[raw.slot]=r;
                }
                if (raw.distance>r.Path.Length+.001f) throw new InvalidOperationException("回收原料超出既有產線路徑。");
                r.Cargo.gameObject.SetActive(true);
                PlaceRaw(r);
                if (raw.stage==C3MaterialState.Processing)
                {
                    machine.Processing=true;
                    machine.Elapsed=data.pressElapsed[r.TargetMachine];
                    float t=machine.Elapsed/ProcessingSeconds;
                    float squash=Mathf.Lerp(1f,.4f,Mathf.Clamp01(t*2f));
                    r.Visual.localScale=Vector3.Scale(r.VisualScale,new Vector3(1f,squash,1f));
                    r.Cargo.transform.SetPositionAndRotation(geometry.Machines[r.TargetMachine].Tray.position+
                        new Vector3((r.Slot-1)*.32f,C3RecyclingLineGeometry.RawRadius*squash,-.2f),Quaternion.identity);
                    geometry.SetPress(r.TargetMachine,Mathf.Sin(Mathf.PI*t));
                }
            }
            foreach (var saved in data.batches)
            {
                int lane=MachineIndex((EcoRecycleCargo.Kind)saved.kind);
                var sources=new MachineWork();
                for (int i=0;i<UnitsPerBale;i++)
                    sources.Slots[i]=records.Single(r=>r.MaterialId==saved.sourceIds[i]);
                var batch=PrepareProduct(lane,sources,official);
                if (saved.travel>batch.Path.Length+.001f) throw new InvalidOperationException("回收成品超出既有出料路徑。");
                batch.Distance=saved.travel;
                batch.Path.Place(batch.Product,batch.Distance,0f,ProductSize,out int segment);
                batch.CurrentRouteSegment=segment;
                batch.OutputReached=sources.Slots[0].State>=C3MaterialState.Outfeeding;
                batch.Collected=sources.Slots[0].State==C3MaterialState.Collected;
                foreach (var source in sources.Slots) source.CurrentRouteSegment=segment;
                batch.Product.SetPositionAndRotation(saved.position,saved.rotation);
                if (batch.Collected) batch.Product.gameObject.AddComponent<BoxCollider>().size=ProductSize;
                batches.Add(batch); work[lane].Completed++;
                batch.Product.gameObject.SetActive(true);
            }
        }
    }
}
