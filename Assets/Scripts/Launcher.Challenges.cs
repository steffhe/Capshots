using UnityEngine;
using UnityEngine.UI;

// The front page's challenges card (under the profile card, top right): today's three daily
// challenges and this week's one with their progress, when they reset, and a line of lifetime stats.
// Also the REJOIN card at the top of the column after a dropped connection (NetworkSession.PendingRejoin).
// Menu only; the progress is counted in a match by Manager.Challenges.cs.
public partial class Launcher
{
    private RectTransform challengesCard;
    private Text[] challengeTitles;
    private Text[] challengeCounts;
    private RectTransform[] challengeFills;
    private Text challengeReset;
    private Text lifetimeLine;
    private Button rejoinButton;

    private const float ChallengeRowHeight = 40f;

    private void BuildChallengesCard()
    {
        RectTransform chrome = MenuChrome();
        int rows = ChallengeRules.DailyCount + 1;
        float height = 34f + rows * ChallengeRowHeight + 16f + 30f;
        Image card = UITheme.NewImage("Challenges Card", chrome, UITheme.Panel, UITheme.PanelRadius);
        UITheme.PanelChrome(card, false);
        challengesCard = card.rectTransform;
        UITheme.Place(challengesCard, new Vector2(1f, 1f), new Vector2(-32f, -170f), new Vector2(400f, height));

        Text heading = UITheme.NewText("Heading", challengesCard, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.MiddleLeft);
        heading.text = "CHALLENGES";
        RowInset(heading.rectTransform, 10f, 18f, 16f, 16f);
        challengeReset = UITheme.NewText("Resets", challengesCard, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleRight);
        RowInset(challengeReset.rectTransform, 10f, 18f, 16f, 16f);

        challengeTitles = new Text[rows];
        challengeCounts = new Text[rows];
        challengeFills = new RectTransform[rows];
        for (int i = 0; i < rows; i++)
        {
            float top = 34f + i * ChallengeRowHeight;
            Text title = UITheme.NewText("Title", challengesCard, UITheme.MenuCaptionSize, UITheme.TextColor, TextAnchor.MiddleLeft);
            title.supportRichText = true;
            RowInset(title.rectTransform, top, 18f, 16f, 125f);
            Text count = UITheme.NewText("Count", challengesCard, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleRight);
            RowInset(count.rectTransform, top, 18f, 16f, 16f);
            Image track = UITheme.NewImage("Track", challengesCard, UITheme.Track, 3f);
            RowInset(track.rectTransform, top + 22f, 6f, 16f, 16f);
            Image fill = UITheme.NewImage("Fill", track.transform, i < ChallengeRules.DailyCount ? UITheme.Accent : UITheme.Reward, 3f);
            UITheme.Stretch(fill.rectTransform);
            challengeTitles[i] = title;
            challengeCounts[i] = count;
            challengeFills[i] = fill.rectTransform;
        }

        lifetimeLine = UITheme.NewText("Lifetime", challengesCard, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        lifetimeLine.supportRichText = true;
        RowInset(lifetimeLine.rectTransform, height - 36f, 24f, 16f, 16f);

        RefreshChallengesCard();
    }

    // A strip hanging from the top (UITheme.Row) with left and right margins
    private static void RowInset(RectTransform rect, float top, float height, float left, float right)
    {
        UITheme.Row(rect, top, height);
        rect.offsetMin = new Vector2(left, rect.offsetMin.y);
        rect.offsetMax = new Vector2(-right, rect.offsetMax.y);
    }

    private void RefreshChallengesCard()
    {
        if (challengesCard == null) return;
        System.DateTime now = System.DateTime.UtcNow;
        if (myProfile.challenges == null || myProfile.challenges.day != ChallengeRules.DayNumber(now))
        {
            myProfile.PrepareChallenges(now);
            Data.SaveProfile(myProfile);
        }
        ChallengeProgress progress = myProfile.challenges;
        for (int i = 0; i < challengeTitles.Length; i++)
        {
            bool weekly = i >= ChallengeRules.DailyCount;
            ChallengeDefinition c = weekly ? progress.Weekly : progress.Daily(i);
            int done = weekly ? progress.weeklyProgress : progress.dailyProgress[i];
            bool complete = done >= c.Target;
            string tag = weekly ? $"<color={UITheme.Hex(UITheme.Reward)}>WEEKLY</color>  " : "";
            challengeTitles[i].text = tag + c.Title;
            challengeTitles[i].color = complete ? UITheme.Success : UITheme.TextColor;
            challengeCounts[i].text = complete ? "DONE" : $"{done}/{c.Target}  ·  {c.Xp} XP";
            challengeFills[i].anchorMax = new Vector2(Mathf.Clamp01(done / (float)c.Target), 1f);
        }

        int hours = Mathf.Max(0, Mathf.CeilToInt((float)(now.Date.AddDays(1) - now).TotalHours));
        challengeReset.text = $"NEW IN {hours}H";

        LifetimeStats life = myProfile.stats;
        string value(string text) => $"<color={UITheme.Hex(UITheme.TextColor)}>{text}</color>";
        lifetimeLine.text = $"MATCHES {value(life.matches.ToString())}   WINS {value(life.WinRate)}   K/D {value(life.KillDeathRatio)}   PLAYED {value(life.TimePlayed)}";
    }

    // After a dropped connection: back into the same match, while it's still on
    private void AddRejoinCard(Transform anchor, ref int index)
    {
        string code = NetworkSession.PendingRejoin;
        if (code == null) return;
        rejoinButton = HomeCard(anchor, ref index, "Rejoin Match", $"Connection lost  ·  back into {code}", UITheme.ButtonStyle.Secondary, () => Rejoin(code), HomeCardHeight);
    }

    private async void Rejoin(string code)
    {
        if (starting) return;
        starting = true;
        NetworkSession.ClearRejoin();
        if (rejoinButton != null) rejoinButton.gameObject.SetActive(false);
        PrepareProfile();
        LoadingScreen.Show("REJOINING " + code);
        Fusion.StartGameResult result = await NetworkSession.JoinByCode(code);
        starting = false;
        if (!result.Ok)
        {
            Debug.LogWarning($"Couldn't rejoin {code}: {result.ShutdownReason}");
            LoadingScreen.Fail(result.ShutdownReason == Fusion.ShutdownReason.GameIsFull ? "THAT MATCH IS FULL" : "THAT MATCH HAS ENDED");
        }
    }
}
