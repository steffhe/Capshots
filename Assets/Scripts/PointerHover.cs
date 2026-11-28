using UnityEngine;
using UnityEngine.EventSystems;

// Controller focus previews the same item as pointer hover.
public class PointerHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
{
    public System.Action Entered, Exited;

    public static PointerHover Add(GameObject target, System.Action entered, System.Action exited)
    {
        PointerHover hover = target.AddComponent<PointerHover>();
        hover.Entered = entered;
        hover.Exited = exited;
        return hover;
    }

    public void OnPointerEnter(PointerEventData eventData) => Entered?.Invoke();
    public void OnPointerExit(PointerEventData eventData) => Exited?.Invoke();
    public void OnSelect(BaseEventData eventData)
    {
        if (MenuNavigation.UsingGamepad) Entered?.Invoke();
    }
    public void OnDeselect(BaseEventData eventData)
    {
        if (MenuNavigation.UsingGamepad) Exited?.Invoke();
    }
}
