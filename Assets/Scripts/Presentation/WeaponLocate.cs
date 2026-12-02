using UnityEngine;

namespace EverWind.Gameplay
{
public sealed class WeaponLocate : MonoBehaviour
{
    public WeaponAnimation Animation;
    public string BackBone = "Bip001 Spine1", HandBone = "Bip001 R Hand";
    public Transform Back, Hand;
    public Vector3 BackPosition, BackEuler;
    public Vector3 HandPosition, HandEuler;
    public Vector3 CombatRunEuler;
    public Vector3 ModelScale = Vector3.one;
    public Vector3 GripPoint;
    private bool combatRunning;

    public void Bind(Animator animator)
    {
        Back = null; Hand = null;
        foreach (var bone in animator.GetComponentsInChildren<Transform>(true))
        {
            if (bone.name == BackBone) Back = bone;
            if (bone.name == HandBone) Hand = bone;
        }
    }

    public void Apply(bool combat, bool running = false)
    {
        running &= combat;
        var anchor = combat ? Hand : Back;
        if (anchor == null || (transform.parent == anchor && combatRunning == running)) return;
        combatRunning = running;
        if (transform.parent != anchor) transform.SetParent(anchor, false);
        transform.localPosition = combat ? HandPosition : BackPosition;
        transform.localRotation = Quaternion.Euler(combat ? HandEuler : BackEuler);
        if (running) transform.localRotation *= Quaternion.Euler(CombatRunEuler);
        transform.localScale = ModelScale;
        if (combat)
            transform.localPosition -= transform.localRotation * Vector3.Scale(GripPoint, ModelScale);
    }
}
}
