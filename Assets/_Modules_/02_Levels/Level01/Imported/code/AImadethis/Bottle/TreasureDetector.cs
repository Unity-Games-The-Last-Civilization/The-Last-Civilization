using UnityEngine;
using TMPro;
using System.Collections.Generic;
using System.Collections;

public class TreasureDetector : MonoBehaviour
{
    public struct ScanRecord
    {
        public Vector3 Position;
        public float Distance;
        public float Timestamp;
    }

    [Header("UI 設定")]
    public TextMeshProUGUI distanceText; // 距離與任務進度提示框

    [Header("互動與浮起設定")]
    public float interactDistance = 2f; // 互動距離門檻 (預設2公尺)
    public float floatSpeed = 2f;         // 浮起速度
    public float targetHeight = 1.5f;     // 指定浮起高度 (Y=1.5)
    public float waitBeforeDestroy = 5.0f; // 浮起後等待消失的時間

    [Header("外部腳本連結 (請將掛有 scanball 的球體拖進來)")]
    public scanball scanBallScript;       // 用來同步掃描球的冷卻與觸發狀態

    [Header("順序寶物清單 (前9個為可挖掘材料：3液體/3金屬/3電路板，第10個改由合成取得電池)")]
    public List<Transform> targetBottles = new List<Transform>();

    [Header("紀錄設定")]
    private Vector3 recordedPosition;
    private List<float> distanceHistory = new List<float>(); // 儲存最多 3 筆距離紀錄 (保留供測試與相容性使用)
    private readonly List<ScanRecord> scanRecords = new List<ScanRecord>(); // 儲存最多 3 筆掃描座標與距離紀錄
    private const int maxHistoryCount = 3;

    public int CollectedCount => currentIndex;
    public int TotalCount => targetBottles.Count;
    // 前 9 個為地面搜索材料（3 工業廢棄液體、3 金屬廢料、3 廢電路板），第 10 個電池改為合成獲得
    public int SearchableCount => targetBottles.Count > 1 ? targetBottles.Count - 1 : targetBottles.Count;
    public int CollectedSearchableCount => Mathf.Min(currentIndex, SearchableCount);
    public IReadOnlyList<ScanRecord> ScanRecords => scanRecords;
    public bool ManagedByVisualHud { get; set; }
    public event System.Action ProgressChanged;
    public event System.Action ScanRecordsChanged;
    private int currentIndex = 0;          // 目前要探測的寶物索引 (0~8 為 9 個材料，合成電池後變為 10)
    private bool isAnimating = false;      // 是否正在進行浮起動畫
    public bool IsAnimating => isAnimating;
    private Level01AudioController audioController;

    public string CurrentMaterialDisplayName
    {
        get
        {
            if (currentIndex < 3) return "工業廢棄液體";
            if (currentIndex < 6) return "金屬廢料";
            if (currentIndex < SearchableCount) return "廢電路板";
            return "合成電池";
        }
    }

    void Start()
    {
        if (scanBallScript == null)
        {
            scanBallScript = FindFirstObjectByType<scanball>();
        }

        // 先建立末日環境、透明空氣牆與無盡延伸地板，再初始化小地圖與視覺化 HUD
        Level01EnvironmentController.EnsureInstalled(gameObject.scene, transform);
        Level01HudController.EnsureInstalled(this, scanBallScript);
        audioController = Level01AudioController.GetOrCreate(gameObject.scene);

        UpdateDistanceUI();
    }

    void Update()
    {
        // 1. 當按下挖掘鍵時，嘗試挖起目前順序的材料（前 9 個）
        if (Level01Input.CanUseTools && Level01Input.PrimaryPressed)
        {
            TryDigUpBottle();
        }

        // 2. 即時更新 UI 顯示
        UpdateDistanceUI();
    }

    // 提供給 scanball 查詢：根據當前已找完的數量，計算出爐的即時冷卻時間
    public float GetCurrentCooldown()
    {
        if (scanBallScript == null) return 10f;
        float baseCooldown = scanBallScript.baseCooldownTime;
        // 每找到一個減去初始秒數的 10% (currentIndex 代表已找到的數量)
        float reducedCooldown = baseCooldown - (baseCooldown * 0.10f * currentIndex);
        // 確保冷卻時間不會小於 0.5 秒
        return Mathf.Max(0.5f, reducedCooldown);
    }

    // 當 scanball 每次成功觸發掃描時，由 scanball 呼叫此方法來新增距離紀錄
    public void TriggerScanRecord()
    {
        recordedPosition = transform.position;
        RecordNewDistance();
    }

    // 計算並新增一筆距離紀錄到清單中（最多保留 3 筆）
    void RecordNewDistance()
    {
        if (currentIndex < SearchableCount && targetBottles[currentIndex] != null)
        {
            Transform currentBottle = targetBottles[currentIndex];
            Vector3 bottlePos = currentBottle.position;

            // 嚴格忽視 Y 軸，只計算 X 與 Z 平面距離
            float flatDistance = Mathf.Sqrt(Mathf.Pow(bottlePos.x - recordedPosition.x, 2) + Mathf.Pow(bottlePos.z - recordedPosition.z, 2));

            // 將新距離加入紀錄清單
            distanceHistory.Add(flatDistance);
            scanRecords.Add(new ScanRecord
            {
                Position = recordedPosition,
                Distance = flatDistance,
                Timestamp = Time.time
            });

            // 如果超過 3 筆，移除最舊的一筆（保持最多 3 筆）
            if (distanceHistory.Count > maxHistoryCount)
            {
                distanceHistory.RemoveAt(0);
            }
            if (scanRecords.Count > maxHistoryCount)
            {
                scanRecords.RemoveAt(0);
            }

            ScanRecordsChanged?.Invoke();
        }
    }

    // 嘗試挖起物件（僅限前 9 個材料；第 10 個電池透過門口面板合成）
    void TryDigUpBottle()
    {
        if (isAnimating) return;

        if (currentIndex >= SearchableCount)
        {
            Debug.Log("所有合成材料皆已蒐集完成，請前往門口旁的電池插入口合成電池！");
            return;
        }

        Transform target = targetBottles[currentIndex];
        if (target == null) return;

        // 計算人物與當前目標在 X-Z 平面的實際距離
        Vector3 myPos = transform.position;
        Vector3 bottlePos = target.position;
        float flatDist = Mathf.Sqrt(Mathf.Pow(myPos.x - bottlePos.x, 2) + Mathf.Pow(myPos.z - bottlePos.z, 2));

        if (audioController == null) audioController = Level01AudioController.GetOrCreate(gameObject.scene);

        // 檢查距離是否小於 interactDistance
        if (flatDist > interactDistance)
        {
            if (audioController != null) audioController.PlayDigMiss(myPos);
            Debug.Log($"【無法挖寶】距離太遠！XZ 平面實際距離為 {flatDist:F2}M (需小於 {interactDistance}M)");
            return;
        }

        // 播放挖掘命中音效並啟動平滑浮起與計時消失協程
        if (audioController != null) audioController.PlayDigStrike(bottlePos);
        StartCoroutine(FloatAndDisappearSequence(target));
    }

    // 協程：從地板慢慢浮起 -> 等待 5 秒 -> 消失 -> 計入進度
    IEnumerator FloatAndDisappearSequence(Transform targetBottle)
    {
        isAnimating = true;

        Vector3 startPos = targetBottle.position;
        Vector3 endPos = new Vector3(startPos.x, targetHeight, startPos.z);

        if (audioController == null) audioController = Level01AudioController.GetOrCreate(gameObject.scene);
        if (audioController != null) audioController.PlayItemFloat(startPos);

        float journey = 0f;
        while (journey < 1f)
        {
            journey += Time.deltaTime * floatSpeed;
            targetBottle.position = Vector3.Lerp(startPos, endPos, journey);
            yield return null;
        }
        targetBottle.position = endPos;

        yield return new WaitForSeconds(waitBeforeDestroy);

        targetBottle.gameObject.SetActive(false);
        if (audioController != null) audioController.PlayItemCollected();

        currentIndex++;
        distanceHistory.Clear(); // 清空舊距離，準備迎接下一個目標
        scanRecords.Clear();
        ProgressChanged?.Invoke();
        ScanRecordsChanged?.Invoke();
        isAnimating = false;

        Debug.Log($"材料已回收！目前進度：{CollectedSearchableCount}/{SearchableCount}");
    }

    // 供 DoorInteraction 在完成 9 合 1 電池合成動畫後呼叫，將第 10 項電池計入總回收進度 (10/10)
    public void MarkCraftedBatteryComplete()
    {
        if (currentIndex < targetBottles.Count)
        {
            currentIndex = targetBottles.Count;
        }
        distanceHistory.Clear();
        scanRecords.Clear();
        ProgressChanged?.Invoke();
        ScanRecordsChanged?.Invoke();
        Debug.Log($"電池合成完成！目前總進度：{currentIndex}/{targetBottles.Count}");
    }

    void UpdateDistanceUI()
    {
        if (distanceText == null || ManagedByVisualHud) return;

        string displayText = $"<b>回收進度: {CollectedSearchableCount}/{SearchableCount}</b>\n";
        displayText += "<b>距離紀錄:</b>\n";

        if (IsAllSearchablesFound())
        {
            displayText += IsAllTreasuresFound() ? "電池已合成\n先在門旁供電，再與鐵捲門互動" : "材料已集齊\n去門口旁的機器合成電池";
        }
        else if (distanceHistory.Count == 0)
        {
            displayText += "尚未進行掃描 (" + Level01Input.Binding("ScanAim") + ")";
        }
        else
        {
            for (int i = 0; i < distanceHistory.Count; i++)
            {
                displayText += $"{i + 1}: {distanceHistory[i]:F2}M\n";
            }
            displayText += $"距離小於{interactDistance:0.#}M可按{Level01Input.Binding("Fire")}挖掘";
        }

        distanceText.text = displayText;
    }

    // 前 9 個合成材料是否全部找完
    public bool IsAllSearchablesFound()
    {
        return currentIndex >= SearchableCount;
    }

    // 包含合成電池在內的全部 10 項是否完成
    public bool IsAllTreasuresFound()
    {
        return currentIndex >= targetBottles.Count;
    }
}
