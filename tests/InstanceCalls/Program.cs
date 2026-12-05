using System.Text;
using AutoHuntTrain.Core.Feed;
using AutoHuntTrain.Core.Marks;
using AutoHuntTrain.Core.Train;

const string LinkMarker = "";
const string LinkInstance1 = "";
const string LinkInstance2 = "";
const string LinkInstance3 = "";
const string HeritageFoundLink = $"{LinkMarker}Heritage Found{LinkInstance1} ( 16.5  , 23.7 )";

(string Text, int Instance)[] standaloneCases =
[
    ("instance TWO. DOS. NI.", 2),
    ("inst two", 2),
    ("Instance Three", 3),
    ("INSTANCE nine", 9),
    ("i2", 2),
    ("i2 now", 2),
    ("inst 3", 3),
    ("instance ②", 2),
    ($"instance {LinkInstance3}", 3),
    ($"i {LinkInstance2}", 2),
    ("swap to two", 2),
    ("move to THREE!", 3),
    ("switch to instance four", 4),
    ("go to second instance", 2),
    ("Third inst", 3),
    ("GO TO 2ND INSTANCE", 2),
    ("i1 done, swap to i2", 2),
    ("instance one done, swap to two", 2),
    ("move 2 min", 0),
    ("move two min", 0),
    ("go to one more", 0),
    ("I one-shot it", 0),
    ("i two", 0),
    ("instead of one", 0),
    ("instance seventeen", 0),
    ("instance twenty", 0),
    ("instance 12", 0),
    ("someone said one", 0),
    ("a second please", 0),
    ("INSTACE 2", 2),
    ("instnce 3", 3),
    ("instancr two", 2),
    ("instances 2", 2),
    ("nstance 4", 4),
    ("swap to instace 3", 3),
    ("go to 2nd instace", 2),
    ("INSTACE TWO", 2),
    ("instant 2", 0),
    ("instead of 2", 0),
    ("distance 2", 0),
    ("insurance 2", 0),
    ("instace twenty", 0),
    ("i2 instant", 2),
];

(string Text, int Number, bool Same, int Linked)[] flagCases =
[
    ($"Vibing at {HeritageFoundLink} instance {LinkInstance2}", 2, false, 1),
    ($"instance {LinkInstance2} {HeritageFoundLink}", 2, false, 1),
    ($"{HeritageFoundLink} instance two", 2, false, 1),
    ($"{HeritageFoundLink} INST THREE", 3, false, 1),
    ($"{HeritageFoundLink} second instance", 2, false, 1),
    ($"{HeritageFoundLink} i2", 2, false, 1),
    ($"{HeritageFoundLink} same", 0, true, 1),
    ($"All together Meow! Onto the next act~ {HeritageFoundLink}", 0, false, 1),
    ($"{LinkMarker}Il Mheg{LinkInstance2} ( 10.0  , 10.0 )", 0, false, 2),
    ($"{LinkMarker}Il Mheg{LinkInstance1} ( 10.0  , 10.0 ) i one-shot it", 0, false, 1),
    ("i1 pull, move 2 min", 1, false, 0),
    ($"{HeritageFoundLink} INSTACE 2", 2, false, 1),
    ($"Instant pull at {HeritageFoundLink}", 0, false, 1),
];

(ExpansionKind? Expansion, int ExtraZoneInstances, int Expected)[] expectedMarkCases =
[
    (ExpansionKind.DT, 0, 12),
    (ExpansionKind.DT, 1, 14),
    (ExpansionKind.DT, 3, 18),
    (ExpansionKind.ShB, 0, 12),
    (ExpansionKind.ARR, 0, 17),
    (ExpansionKind.ARR, 2, 19),
    (null, 1, 0),
];

const string RelayHeader = "Kind: Hunt Train\nHunt: Dawntrail\nStart Zone: Heritage Found\nAetheryte: Unknown\nWorld: Garuda\nPosted: 01:26 PM\n\n";

(string Text, float X, float Y)[] coordinateCases =
[
    ($"{RelayHeader}Garuda 7.x A14 Heritage found  ( 31.9  , 25.6 )  ins1", 31.9f, 25.6f),
    ("Start at Wachunpelo (24x16) in 10", 24f, 16f),
    ("Start at Wachunpelo ( 24 X 16.5 )", 24f, 16.5f),
    ("starting (in 10-15 min) at (2x)", 0f, 0f),
    ("(0, 0)", 0f, 0f),
];

(string Text, string Phrase, bool Named)[] phraseCases =
[
    ($"{RelayHeader}Garuda 7.x A14 Heritage found ( 31.9 , 25.6 ) ins1", "Heritage Found", true),
    ("Lakelands tour", "Lakeland", false),
    ("Start: Kozama'uka, Ok'hanu", "Kozama'uka", true),
    ("tempest-bound", "Tempest", true),
];

var failures = 0;
for (var caseIndex = 0; caseIndex < standaloneCases.Length; caseIndex++)
{
    var (text, instance) = standaloneCases[caseIndex];
    var parsed = InstanceHints.ParseStandalone(text);
    Check(parsed == instance, $"standalone \"{Visible(text)}\" calls {instance} (read {parsed})");
}

for (var caseIndex = 0; caseIndex < flagCases.Length; caseIndex++)
{
    var (text, number, same, linked) = flagCases[caseIndex];
    var hint = InstanceHints.Parse(text);
    var expected = new InstanceHint(number, same, linked);
    Check(hint == expected, $"flag \"{Visible(text)}\" reads {expected} (read {hint})");
}

for (var caseIndex = 0; caseIndex < expectedMarkCases.Length; caseIndex++)
{
    var (expansion, extraZoneInstances, expected) = expectedMarkCases[caseIndex];
    var counted = ExpectedMarks.For(expansion, extraZoneInstances);
    Check(counted == expected, $"{expansion?.ToString() ?? "unknown"} with {extraZoneInstances} extra zone instance(s) expects {expected} A ranks (counted {counted})");
}

for (var caseIndex = 0; caseIndex < coordinateCases.Length; caseIndex++)
{
    var (text, x, y) = coordinateCases[caseIndex];
    var read = AnnouncementBody.TryReadCoordinates(text, out var coordinates);
    var expectRead = x > 0f;
    Check(read == expectRead && (!read || (coordinates.X == x && coordinates.Y == y)), $"post \"{Visible(text)}\" gives map spot {(expectRead ? $"({x}, {y})" : "none")} (read {(read ? coordinates.ToString() : "none")})");
}

Check(AnnouncementBody.ReadHeaderField(RelayHeader, AnnouncementBody.StartZoneLabel) == "Heritage Found", "the relay header's start zone reads Heritage Found");
for (var caseIndex = 0; caseIndex < phraseCases.Length; caseIndex++)
{
    var (text, phrase, named) = phraseCases[caseIndex];
    var found = AnnouncementBody.NamesPhrase(text, AnnouncementBody.BodyStart(text), phrase);
    Check(found == named, $"post \"{Visible(text)}\" {(named ? "names" : "does not name")} {phrase} (read {found})");
}

Console.WriteLine(failures == 0 ? "All checks passed" : $"{failures} checks failed");
return failures == 0 ? 0 : 1;

void Check(bool condition, string name)
{
    if (!condition)
    {
        failures++;
        Console.WriteLine($"FAIL: {name}");
        return;
    }

    Console.WriteLine($"PASS: {name}");
}

// The game's private use glyphs print as boxes in a console.
static string Visible(string text)
{
    var builder = new StringBuilder(text.Length);
    for (var index = 0; index < text.Length; index++)
    {
        var character = text[index];
        if (character == '\n')
        {
            builder.Append(" | ");
            continue;
        }

        if (character is >= '' and <= '')
        {
            builder.Append($"<U+{(int)character:X4}>");
            continue;
        }

        builder.Append(character);
    }

    return builder.ToString();
}
