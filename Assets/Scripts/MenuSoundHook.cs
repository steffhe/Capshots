using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// Plays MenuAudio's blips for one button or toggle: pointed at, picked with a
// controller, pressed. A finger touching a button only presses it: no hover blip as well.
public class MenuSoundHook : MonoBehaviour, IPointerEnterHandler, ISelectHandler
{
    private Selectable selectable;

    private void Awake()
    {
        selectable = GetComponent<Selectable>();
        if (selectable is Button button) button.onClick.AddListener(OnPressed);
        else if (selectable is Toggle toggle) toggle.onValueChanged.AddListener(_ => OnPressed());
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (IsTouch(eventData)) return;
        if (selectable != null && selectable.IsInteractable()) MenuAudio.Hovered();
    }

    // The Input System's UI module says what kind of pointer it was; the old module numbers touches
    // from 0 and the mouse below 0
    private static bool IsTouch(PointerEventData eventData) =>
        eventData is ExtendedPointerEventData extended ? extended.pointerType == UIPointerType.Touch : eventData.pointerId >= 0;

    // Moving between buttons with a controller or the keyboard (pointing is OnPointerEnter's)
    public void OnSelect(BaseEventData eventData)
    {
        if (MenuNavigation.UsingGamepad && selectable != null && selectable.IsInteractable()) MenuAudio.Hovered();
    }

    private void OnPressed() => MenuAudio.Pressed();
}
