using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using CommonUsages = UnityEngine.XR.CommonUsages;

namespace Gravity
{
    /// <summary>
    /// Entrada unificada: controles do Quest (API XR InputDevices, funciona com OpenXR)
    /// e teclado/mouse no desktop (Input System novo ou antigo, o que estiver ativo).
    /// </summary>
    public class AppInput
    {
        public struct Hand
        {
            public bool Valid;
            public Vector3 Position;     // espaço de rastreamento (filho do rig)
            public Quaternion Rotation;
            public bool Grip, GripDown;
            public bool Trigger, TriggerDown;
            public bool Primary, PrimaryDown;     // A / X
            public bool Secondary, SecondaryDown; // B / Y
            public Vector2 Stick;
            public bool AimValid;              // pose de apontar (OpenXR "pointer"), melhor para o raio
            public Vector3 AimPosition;
            public Quaternion AimRotation;
        }

        static readonly InputFeatureUsage<Vector3> PointerPosition = new InputFeatureUsage<Vector3>("PointerPosition");
        static readonly InputFeatureUsage<Quaternion> PointerRotation = new InputFeatureUsage<Quaternion>("PointerRotation");

        public Hand Left, Right;

        public void UpdateXR()
        {
            Read(XRNode.LeftHand, ref Left);
            Read(XRNode.RightHand, ref Right);
        }

        static void Read(XRNode node, ref Hand h)
        {
            var dev = InputDevices.GetDeviceAtXRNode(node);
            bool prevGrip = h.Grip, prevTrig = h.Trigger, prevA = h.Primary, prevB = h.Secondary;
            h.Valid = dev.isValid;
            if (!h.Valid) { h.Grip = h.Trigger = h.Primary = h.Secondary = h.AimValid = false; h.Stick = Vector2.zero; }
            else
            {
                dev.TryGetFeatureValue(CommonUsages.devicePosition, out h.Position);
                dev.TryGetFeatureValue(CommonUsages.deviceRotation, out h.Rotation);
                dev.TryGetFeatureValue(CommonUsages.gripButton, out h.Grip);
                dev.TryGetFeatureValue(CommonUsages.triggerButton, out h.Trigger);
                dev.TryGetFeatureValue(CommonUsages.primaryButton, out h.Primary);
                dev.TryGetFeatureValue(CommonUsages.secondaryButton, out h.Secondary);
                dev.TryGetFeatureValue(CommonUsages.primary2DAxis, out h.Stick);
                h.AimValid = dev.TryGetFeatureValue(PointerPosition, out h.AimPosition)
                             && dev.TryGetFeatureValue(PointerRotation, out h.AimRotation);
            }
            h.GripDown = h.Grip && !prevGrip;
            h.TriggerDown = h.Trigger && !prevTrig;
            h.PrimaryDown = h.Primary && !prevA;
            h.SecondaryDown = h.Secondary && !prevB;
        }

        public static bool HeadPose(out Vector3 pos, out Quaternion rot)
        {
            var dev = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            pos = Vector3.zero; rot = Quaternion.identity;
            if (!dev.isValid) dev = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!dev.isValid) return false;
            bool okPos = dev.TryGetFeatureValue(CommonUsages.centerEyePosition, out pos)
                         || dev.TryGetFeatureValue(CommonUsages.devicePosition, out pos);
            bool okRot = dev.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rot)
                         || dev.TryGetFeatureValue(CommonUsages.deviceRotation, out rot);
            // só vale com posição E rotação válidas: antes, se a rotação faltasse num quadro, a câmera ia para a rotação
            // zero (olhando para a frente do mundo) e a vista "pulava"
            float q2 = rot.x * rot.x + rot.y * rot.y + rot.z * rot.z + rot.w * rot.w;
            return okPos && okRot && q2 > 0.5f && q2 < 1.5f && !float.IsNaN(pos.x);
        }

        // ---------- Desktop ----------

        public enum K { Pause, Faster, Slower, Normal, Panel, Restart }

        public static bool KeyDown(K k)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return false;
            switch (k)
            {
                case K.Pause: return kb.spaceKey.wasPressedThisFrame;
                case K.Faster: return kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame || kb.periodKey.wasPressedThisFrame;
                case K.Slower: return kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame || kb.commaKey.wasPressedThisFrame;
                case K.Normal: return kb.nKey.wasPressedThisFrame;
                case K.Panel: return kb.hKey.wasPressedThisFrame;
                case K.Restart: return kb.rKey.wasPressedThisFrame;
            }
            return false;
#elif ENABLE_LEGACY_INPUT_MANAGER
            switch (k)
            {
                case K.Pause: return Input.GetKeyDown(KeyCode.Space);
                case K.Faster: return Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.Period);
                case K.Slower: return Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus) || Input.GetKeyDown(KeyCode.Comma);
                case K.Normal: return Input.GetKeyDown(KeyCode.N);
                case K.Panel: return Input.GetKeyDown(KeyCode.H);
                case K.Restart: return Input.GetKeyDown(KeyCode.R);
            }
            return false;
#else
            return false;
#endif
        }

        /// <summary>Movimento do mouse (pixels) enquanto o botão dado (0 esquerdo, 1 direito) está pressionado.</summary>
        public static Vector2 MouseDrag(int button)
        {
#if ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            if (m == null) return Vector2.zero;
            bool held = button == 0 ? m.leftButton.isPressed : m.rightButton.isPressed;
            return held ? m.delta.ReadValue() : Vector2.zero;
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (!Input.GetMouseButton(button)) return Vector2.zero;
            return new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 10f;
#else
            return Vector2.zero;
#endif
        }

        public static float MouseScroll()
        {
#if ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            return m == null ? 0f : m.scroll.ReadValue().y / 120f;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return Input.mouseScrollDelta.y;
#else
            return 0f;
#endif
        }

        /// <summary>Posição do mouse em pixels (origem no canto inferior esquerdo, como no Unity).</summary>
        public static bool MouseState(out Vector2 pos, out bool held)
        {
#if ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            if (m == null) { pos = Vector2.zero; held = false; return false; }
            pos = m.position.ReadValue();
            held = m.leftButton.isPressed;
            return true;
#elif ENABLE_LEGACY_INPUT_MANAGER
            pos = Input.mousePosition;
            held = Input.GetMouseButton(0);
            return true;
#else
            pos = Vector2.zero; held = false; return false;
#endif
        }

        static readonly List<XRDisplaySubsystem> _displays = new List<XRDisplaySubsystem>();

        /// <summary>VR ligado: algum display XR (OpenXR) rodando. XRSettings.isDeviceActive sozinho pode ficar falso com o OpenXR.</summary>
        public static bool XRActive
        {
            get
            {
                if (XRSettings.isDeviceActive) return true;
                // OpenXR carregado (Quest no Link): continua em modo VR mesmo se o display piscar por um instante
                var gs = UnityEngine.XR.Management.XRGeneralSettings.Instance;
                if (gs != null && gs.Manager != null && gs.Manager.activeLoader != null) return true;
                SubsystemManager.GetSubsystems(_displays);
                foreach (var d in _displays) if (d.running) return true;
                return false;
            }
        }
    }
}
