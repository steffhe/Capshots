using System;

// Shared, tested geometry for a small squad stage and bounded result actions.
public static class LobbyPresentationRules
{
    public static int VisiblePads(int capacity, int occupied)
    {
        if (capacity <= 0) return 0;
        // Keep one invitation bay where possible; no need to reserve four empty platforms.
        return Math.Min(capacity, Math.Max(1, Math.Min(capacity, Math.Max(0, occupied) + 1)));
    }

    public static float StageSize(int count, float aspect, float spacing) =>
        Math.Max(1.58f, (Math.Max(0, count - 1) * spacing + 2.65f) / (2f * Math.Max(1f, aspect)));

    public static float FitSize(float width, float height, float aspect, float regionWidth, float regionHeight) =>
        Math.Max(1.15f, Math.Max(width / (2f * Math.Max(.1f,aspect) * Math.Max(.1f,regionWidth)), height / (2f * Math.Max(.1f,regionHeight))));

    // A perspective lineup has depth: allow for the nearest geometry and the
    // off-centre viewport's parallax instead of assuming an orthographic plane.
    public static float PerspectiveDepthAllowance(float nearDepth, float farDepth, float centerX, float centerY, float width, float height)
    {
        float span = Math.Max(0f, farDepth-nearDepth);
        float parallax = Math.Max(Math.Abs(centerX-.5f)/Math.Max(.1f,width), Math.Abs(centerY-.5f)/Math.Max(.1f,height));
        return Math.Max(.15f, -nearDepth + span*parallax + .20f);
    }

    // Each label owns one disjoint lane in the usable stage region. Values are normalized.
    public static float NameplateWidth(float regionWidth,int count,float preferredWidth,float gap) =>
        Math.Max(0f,Math.Min(preferredWidth,regionWidth/Math.Max(1,count)-gap));

    public static float NameplateCenter(float regionStart,float regionWidth,int count,int rank,float width,float desired)
    {
        float lane=regionWidth/Math.Max(1,count);
        float low=regionStart+rank*lane+width*.5f, high=regionStart+(rank+1)*lane-width*.5f;
        return Math.Max(low,Math.Min(high,desired));
    }

    public static float LaunchProgress(float elapsed) => Math.Max(0f,Math.Min(1f,(elapsed-.7f)/2.3f));

    public static float FooterActionWidth(float width, int actions, bool compact) =>
        Math.Min(compact ? 216f : 238f, Math.Max(1f, (width * .66f - 24f - (actions - 1) * 8f) / Math.Max(1, actions)));

    public static float FooterActionLeft(float width, int actions, float buttonWidth, int index) =>
        width - 18f - actions * buttonWidth - (actions - 1) * 8f + index * (buttonWidth + 8f);
}
