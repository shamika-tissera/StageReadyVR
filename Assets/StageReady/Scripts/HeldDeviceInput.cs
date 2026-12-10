using Oculus.Interaction;
using UnityEngine;
using UnityEngine.Events;

namespace StageReady
{
    /// <summary>
    /// Buttons on a handheld prop (presentation clicker, laser pointer) that work while you hold it
    /// with the Meta Interaction SDK grab.
    ///   Controllers: index trigger of the hand holding it = primary button,
    ///                thumbstick click = secondary (e.g. previous slide). The stick itself stays free for teleport/turn.
    ///   Hand tracking: index-finger pinch of the holding hand = primary button.
    /// The prop is grabbed with the grip / whole hand (palm grab), so the trigger stays free for the button.
    /// Keyboard (editor testing): N = primary, B = secondary while held.
    /// </summary>
    public class HeldDeviceInput : MonoBehaviour
    {
        [Tooltip("The ISDK Grabbable on this prop.")]
        public Grabbable grabbable;
        public UnityEvent onPrimaryDown = new UnityEvent();
        public UnityEvent onPrimaryUp = new UnityEvent();
        public UnityEvent onSecondary = new UnityEvent();

        OVRCameraRig m_Rig;
        bool m_Held, m_Left, m_Armed, m_PrimaryDown;

        void Update()
        {
            bool held = grabbable && grabbable.SelectingPointsCount > 0;
            if (held && !m_Held) OnGrab();
            if (!held && m_Held && m_PrimaryDown) { m_PrimaryDown = false; onPrimaryUp.Invoke(); }
            m_Held = held;
            if (!held) return;

            var touch = m_Left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            var hand = m_Left ? OVRInput.Controller.LHand : OVRInput.Controller.RHand;
            bool primary = OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger, touch) || OVRInput.Get(OVRInput.Button.One, hand);
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.nKey.isPressed) primary = true;

            // only react once the button was released after the grab (no accidental click on pick-up)
            if (!primary) m_Armed = true;
            if (m_Armed && primary && !m_PrimaryDown) { m_PrimaryDown = true; onPrimaryDown.Invoke(); }
            else if (!primary && m_PrimaryDown) { m_PrimaryDown = false; onPrimaryUp.Invoke(); }

            if (OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick, touch) || (kb != null && kb.bKey.wasPressedThisFrame))
                onSecondary.Invoke();
        }

        void OnGrab()
        {
            m_Armed = false;
            if (!m_Rig) m_Rig = FindAnyObjectByType<OVRCameraRig>();
            if (!m_Rig) { m_Left = false; return; }
            float dl = (m_Rig.leftHandAnchor.position - transform.position).sqrMagnitude;
            float dr = (m_Rig.rightHandAnchor.position - transform.position).sqrMagnitude;
            m_Left = dl < dr;
        }
    }
}
