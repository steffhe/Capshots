using UnityEngine;

// The plasma globe's lightning (see PlayerCap): bolts from the coil on top of the head and from the
// head itself out to the glass, each in three crooked segments getting thinner, jumping to new places
// several times a second. They keep off the front of the face. Only a look: nothing is sent.
public class HatArcs : MonoBehaviour
{
    private Transform[] segments; // three for each bolt, from its root out to the glass
    private Vector3 coil, glass;
    private float head, radius, width;
    private float next;

    // segments: thin cylinders (Unity's, 2 tall) under this object, which sits at the head's centre,
    // three for each bolt. coil: where every other bolt starts; the rest start on the head (its
    // radius). glass, radius: the globe's centre and how far from it the bolts reach (metres)
    public void Setup(Transform[] segments, Vector3 coil, float head, Vector3 glass, float radius, float width)
    {
        this.segments = segments;
        this.coil = coil;
        this.head = head;
        this.glass = glass;
        this.radius = radius;
        this.width = width;
        Jump();
    }

    private void Update()
    {
        if (segments == null || Time.time < next) return;
        Jump();
    }

    private void Jump()
    {
        next = Time.time + Random.Range(0.05f, 0.14f);
        for (int i = 0; i + 2 < segments.Length; i += 3)
        {
            bool fromCoil = i % 2 == 0;
            Vector3 way = Random.onUnitSphere;
            // From the coil: up and outwards. From the head: round its sides and back.
            if (fromCoil) way.y = Mathf.Abs(way.y) * 0.8f + 0.15f;
            else
            {
                way.y = way.y * 0.6f + 0.15f;
                if (way.z > 0f) way.z *= way.y > 0.45f ? 1f : -1f;
            }
            Vector3 end = glass + way.normalized * radius;
            Vector3 root = fromCoil ? coil : end.normalized * head;
            Vector3 along = end - root;
            float crook = along.magnitude * 0.22f;
            Vector3 first = root + along * 0.35f + Random.insideUnitSphere * crook, second = root + along * 0.7f + Random.insideUnitSphere * crook;
            Place(segments[i], root, first, width);
            Place(segments[i + 1], first, second, width * 0.75f);
            Place(segments[i + 2], second, end, width * 0.5f);
        }
    }

    private static void Place(Transform segment, Vector3 from, Vector3 to, float width)
    {
        if (segment == null) return;
        Vector3 along = to - from;
        segment.localPosition = (from + to) * 0.5f;
        segment.localRotation = Quaternion.FromToRotation(Vector3.up, along);
        segment.localScale = new Vector3(width, along.magnitude * 0.5f, width);
    }
}
