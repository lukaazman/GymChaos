using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>One frame of kart control, shared by the player and the AI.</summary>
public struct GymRaceDriveInput
{
    public float Throttle;
    public float Brake;
    public float Steer;
    public bool DriftHeld;
    public bool BoostPressed;
    public bool LookBack;
    public bool RespawnPressed;
    public bool HornPressed;
    public bool ItemPressed;
}

/// <summary>
/// Player race controls (Mario Kart style):
/// W / Up / RT accelerate, S / Down / LT brake and reverse, A-D / arrows /
/// left stick steer, Space / right mouse / RB drift, Left Shift / left mouse /
/// gamepad A boost, E / gamepad X item (chaos), Q / LB look back, R / Y
/// respawn, H horn. Esc stays pause.
/// </summary>
public static class GymRaceInput
{
    // Digital keys ramp the steer like hands turning a wheel: full lock in
    // about 0.2 s, back to centre faster. The stick is already analog.
    private const float KeySteerRate = 5f;
    private const float KeySteerReturnRate = 8f;
    private static float keySteer;

    internal static float SmoothKeySteer(float current, float target, float dt)
    {
        bool returning = Mathf.Abs(target) < Mathf.Abs(current) || target * current < 0f;
        return Mathf.MoveTowards(
            current, target, (returning ? KeySteerReturnRate : KeySteerRate) * dt);
    }

    public static GymRaceDriveInput Read()
    {
        GymRaceDriveInput input = new GymRaceDriveInput();
        float keyTarget = 0f;
#if ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        Gamepad pad = Gamepad.current;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) input.Throttle = 1f;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) input.Brake = 1f;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) keyTarget -= 1f;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) keyTarget += 1f;
            input.DriftHeld |= keyboard.spaceKey.isPressed;
            input.BoostPressed |= keyboard.leftShiftKey.wasPressedThisFrame;
            input.LookBack |= keyboard.qKey.isPressed;
            input.RespawnPressed |= keyboard.rKey.wasPressedThisFrame;
            input.HornPressed |= keyboard.hKey.wasPressedThisFrame;
            input.ItemPressed |= keyboard.eKey.wasPressedThisFrame;
        }
        if (mouse != null)
        {
            input.DriftHeld |= mouse.rightButton.isPressed;
            input.BoostPressed |= mouse.leftButton.wasPressedThisFrame;
        }
        if (pad != null)
        {
            input.Throttle = Mathf.Max(input.Throttle, pad.rightTrigger.ReadValue());
            input.Brake = Mathf.Max(input.Brake, pad.leftTrigger.ReadValue());
            float stick = pad.leftStick.ReadValue().x;
            if (Mathf.Abs(stick) > 0.12f)
            {
                input.Steer += stick;
            }
            input.DriftHeld |= pad.rightShoulder.isPressed;
            input.BoostPressed |= pad.buttonSouth.wasPressedThisFrame;
            input.LookBack |= pad.leftShoulder.isPressed;
            input.RespawnPressed |= pad.buttonNorth.wasPressedThisFrame;
            input.HornPressed |= pad.leftStickButton.wasPressedThisFrame;
            input.ItemPressed |= pad.buttonWest.wasPressedThisFrame;
        }
#else
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) input.Throttle = 1f;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) input.Brake = 1f;
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) keyTarget -= 1f;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) keyTarget += 1f;
        input.DriftHeld = Input.GetKey(KeyCode.Space) || Input.GetMouseButton(1);
        input.BoostPressed = Input.GetKeyDown(KeyCode.LeftShift) || Input.GetMouseButtonDown(0);
        input.LookBack = Input.GetKey(KeyCode.Q);
        input.RespawnPressed = Input.GetKeyDown(KeyCode.R);
        input.HornPressed = Input.GetKeyDown(KeyCode.H);
        input.ItemPressed = Input.GetKeyDown(KeyCode.E);
#endif
        keySteer = SmoothKeySteer(keySteer, keyTarget, Time.deltaTime);
        input.Steer = Mathf.Clamp(input.Steer + keySteer, -1f, 1f);
        return input;
    }
}
