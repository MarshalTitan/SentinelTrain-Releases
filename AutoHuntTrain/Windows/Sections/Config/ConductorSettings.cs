using AutoHuntTrain.Core.Localization;
using Glasswork.Backend;

namespace AutoHuntTrain.Windows.Sections.Config;

internal static class ConductorSettings
{
    private const int LateJoinSecondsMin = 0;
    private const int LateJoinSecondsMax = 600;
    private const int LateJoinSecondsStep = 15;
    private const int IdleMinutesMin = 1;
    private const int IdleMinutesMax = 120;
    private const int QuietMinutesMin = 2;
    private const int QuietMinutesMax = 30;
    private const int QuietMinutesStep = 1;

    private static ValueText lateJoinText;
    private static SliderFormat idleFormat;
    private static ValueText quietText;

    public static void Draw(Configuration configuration)
    {
        if (Gw.BeginSection(Loc.T(L.Ride.SettingsGroup)))
        {
            var shout = configuration.ListenShout;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.ListenShout), Loc.T(L.Ride.ListenShoutHelp), "##aht_conductor_shout", ref shout))
            {
                configuration.ListenShout = shout;
                configuration.SaveDebounced();
            }

            var yell = configuration.ListenYell;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.ListenYell), Loc.T(L.Ride.ListenYellHelp), "##aht_conductor_yell", ref yell))
            {
                configuration.ListenYell = yell;
                configuration.SaveDebounced();
            }

            var say = configuration.ListenSay;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.ListenSay), Loc.T(L.Ride.ListenSayHelp), "##aht_conductor_say", ref say))
            {
                configuration.ListenSay = say;
                configuration.SaveDebounced();
            }

            DrawLimits(configuration);

            var endOnPhrase = configuration.EndOnConductorPhrase;
            if (SettingsControls.ToggleRow(Loc.T(L.Ride.EndOnPhrase), Loc.T(L.Ride.EndOnPhraseHelp), "##aht_conductor_endphrase", ref endOnPhrase))
            {
                configuration.EndOnConductorPhrase = endOnPhrase;
                configuration.SaveDebounced();
            }
        }

        Gw.EndSection();
    }

    private static void DrawLimits(Configuration configuration)
    {
        var lateJoin = configuration.LateJoinLimitSeconds;
        if (SettingsControls.StepperRow(Loc.T(L.Ride.LateJoin), lateJoinText.For(lateJoin, Loc.T(L.Safety.SecondsFormat)), Loc.T(L.Ride.LateJoinHelp),
                "##aht_conductor_latejoin", ref lateJoin, LateJoinSecondsMin, LateJoinSecondsMax, LateJoinSecondsStep))
        {
            configuration.LateJoinLimitSeconds = lateJoin;
            configuration.SaveDebounced();
        }

        var idle = configuration.IdleLimitMinutes;
        if (SettingsControls.SliderRow(Loc.T(L.Ride.IdleLimit), Loc.T(L.Ride.IdleLimitHelp), "##aht_conductor_idle", ref idle, IdleMinutesMin, IdleMinutesMax,
                idleFormat.For(Loc.T(L.Safety.MinutesFormat))))
        {
            configuration.IdleLimitMinutes = idle;
            configuration.SaveDebounced();
        }

        var quiet = configuration.QuietEndMinutes;
        if (SettingsControls.StepperRow(Loc.T(L.Ride.QuietEnd), quietText.For(quiet, Loc.T(L.Safety.MinutesFormat)), Loc.T(L.Ride.QuietEndHelp),
                "##aht_conductor_quiet", ref quiet, QuietMinutesMin, QuietMinutesMax, QuietMinutesStep))
        {
            configuration.QuietEndMinutes = quiet;
            configuration.SaveDebounced();
        }
    }
}
