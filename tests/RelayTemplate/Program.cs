using AutoHuntTrain.Core.Feed;

var failures = 0;

var full = new RelayFacts("Dawntrail", string.Empty, "Siren", "Kozama'uka", "(9.0, 12.0)", "i2", "Ok'Hanu");
var bare = new RelayFacts("Endwalker", string.Empty, "Sophia", "Thavnair", string.Empty, string.Empty, string.Empty);
var sRank = new RelayFacts("Dawntrail", "Neyoozoteel", "Siren", "Yak T'el", "<flag>", string.Empty, "Iq Br'aax");
const string BuiltInTrain = "{expansion} train on {world}! {zone} {coords} {instance} - {aetheryte}";
const string BuiltInSRank = "{creature} on {world}! {zone} {coords} {instance} - {aetheryte}";

Check(RelayTemplate.Expand(BuiltInTrain, full), "Dawntrail train on Siren! Kozama'uka (9.0, 12.0) i2 - Ok'Hanu", "the built-in train text in placeholders reads like the built-in line");
Check(RelayTemplate.Expand(BuiltInTrain, bare), "Endwalker train on Sophia! Thavnair", "missing facts leave no double spaces and no dangling dash");
Check(RelayTemplate.Expand(BuiltInSRank, sRank), "Neyoozoteel on Siren! Yak T'el <flag> - Iq Br'aax", "an S rank names its creature and keeps the <flag> link");
Check(RelayTemplate.Expand("Next: {EXPANSION} @ {World} {Zone}", full), "Next: Dawntrail @ Siren Kozama'uka", "placeholders match in any letter case");
Check(RelayTemplate.Expand("{world} {unknown} {zone", full), "Siren {unknown} {zone", "text in braces that is no placeholder stays as written");
Check(RelayTemplate.Expand("   {creature}  {world}   ", full), "Siren", "an empty placeholder takes its space along and the line is trimmed");
Check(RelayTemplate.Expand("{zone}{coords}", full), "Kozama'uka(9.0, 12.0)", "placeholders written together stay together");
Check(RelayTemplate.Expand("Train - see you there", full), "Train - see you there", "a dash inside the line stays");
Check(RelayTemplate.Expand(string.Empty, full), string.Empty, "an empty template expands to nothing");

Console.WriteLine(failures == 0 ? "All checks passed" : $"{failures} checks failed");
return failures == 0 ? 0 : 1;

void Check(string actual, string expected, string name)
{
    if (actual != expected)
    {
        failures++;
        Console.WriteLine($"FAIL: {name}: expected \"{expected}\", got \"{actual}\"");
        return;
    }

    Console.WriteLine($"PASS: {name}");
}
