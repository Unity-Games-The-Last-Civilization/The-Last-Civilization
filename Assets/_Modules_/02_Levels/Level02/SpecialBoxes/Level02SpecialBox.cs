using UnityEngine;

public enum Level02SpecialKind { Light, Detector }

/// <summary>
/// 標示特殊箱的種類。要增加數量時，直接在場景複製整個箱子即可。
/// 搬運控制器認得這個元件；物件名稱與一般箱、星星箱不同，所以不影響星星平台計數。
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(BoxCollider))]
public sealed class Level02SpecialBox : MonoBehaviour
{
    [SerializeField] private Level02SpecialKind kind;
    private Rigidbody body;
    private BoxCollider shape;

    public Level02SpecialKind Kind => kind;
    public Vector3 Center => shape.bounds.center;
    // 拿在手上的箱子是 kinematic，不算放好。
    public bool IsResting => !body.isKinematic && body.velocity.sqrMagnitude < 0.04f;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        shape = GetComponent<BoxCollider>();
    }
}
