using SDGAdventure.SharedPlayer;
using UnityEngine;

/// <summary>角色走路碰到箱子時把箱子推開。CharacterController 本身不會推動剛體，所以在碰撞回呼裡給箱子速度。</summary>
[RequireComponent(typeof(CharacterController))]
public sealed class Level02BoxPusher : MonoBehaviour
{
    [SerializeField, Min(0f)] private float pushSpeed = 1.8f;
    [Tooltip("極小的上抬速度，讓箱子滑過地板接縫而不會卡住翻倒。")]
    [SerializeField, Range(0f, 1f)] private float seamLift = 0.3f;

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        Rigidbody body = hit.rigidbody;
        // 拿在手上的箱子是 kinematic；踩在箱子上面時不推。
        if (body == null || body.isKinematic || Mathf.Abs(hit.normal.y) > 0.5f) return;
        if (!Level02BoxCarryController.IsBoxBody(body)) return;
        Vector3 direction = new Vector3(-hit.normal.x, 0f, -hit.normal.z).normalized;
        Vector3 velocity = body.velocity;
        float current = Vector3.Dot(velocity, direction);
        if (current >= pushSpeed) return;
        velocity += direction * (pushSpeed - current);
        if (velocity.y > -0.5f) velocity.y = Mathf.Max(velocity.y, seamLift);
        body.velocity = velocity;
        // 避免玩家衝撞時物理引擎把箱子彈飛。
        body.maxDepenetrationVelocity = pushSpeed;
        body.angularVelocity = new Vector3(0f, body.angularVelocity.y, 0f);
    }
}
