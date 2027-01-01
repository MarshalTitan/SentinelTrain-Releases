# Sentinel Train

Sentinel Train is an independent Dalamud API 15 hunt-train plugin maintained by MarshalTitan. Open the Train window with `/strain` and settings with `/strain config`.

Based on Auto Hunt Train by XeldarAlz  
https://gitlab.com/grindless/ffxiv-autohunttrain

## Obstacle recovery in 0.1.1.6

On ordinary ground trips, Train can ask MappingTheRealm for a detour, then try flying over the obstacle when the territory, travel preferences and mount state allow it. The original destination and time budget remain in force. Walks to aethernet access, NPCs, marks and the last stretch after landing can detour on foot. Train retains its own mark approach, landing, combat and waiting-position safeguards.

## Navigation in 0.1.1.1

Open `/strain deps` to check MappingTheRealm readiness. For installed copies, use **Open Settings** and follow any prompts to enable or update the plugin. If it is missing, copy the Puni.sh repository `https://love.puni.sh/ment.json`. Add it to Dalamud, install and enable [MappingTheRealm (MTR) 2.0+](https://github.com/PunishXIV/MappingTheRealm). Train uses native IPC for local navigation and the same saved flight preference, mark validation, catch-up and dismount logic. Let a new territory finish loading before retrying. Lifestream still handles the checked aetheryte, aethernet, instance, World and data center transfers. Keep BossMod for combat.

Train reserves movement for an active run, including standalone goto and transfers. Hub pause keeps a pausable ride, while a standalone journey stops. Resume rechecks the current link. If a Lifestream transfer did not immediately report busy or the client reloaded, check it separately after a stop. Please supervise the first runs, especially layered terrain, flight and instance changes.

## Public project and release 0.1.1.1

[SentinelTrain-Releases](https://github.com/MarshalTitan/SentinelTrain-Releases) is the canonical source and distribution project. Develop here on `main`. Each published `vX.Y.Z.W` tag identifies the commit that produced both release ZIPs. Keep the same Sentinel Dalamud feed and plugin identity for updates.

Expand **History → Hunting performance** to compare monitored journeys. Train records the start and destination in 100-yalm cells in local ride history. Timings compare at most the 15 most recent prior credits between matching cells for each method. Each method needs three samples. The quicker method appears only for a difference of at least five seconds and 15 percent. Transfers, unobserved travel, interrupted routes and unresolved marks are excluded from the comparison. A teleport request followed by loading is observational evidence and does not establish its precise cost. Old records without cells retain the zone estimate. Clearing history removes the measurements. None of these estimates change travel, combat or conductor logic.

The performance panel also breaks down reports, arrivals, tags, credits and observed misses, with a link to the closest retained Rewind event. Rewind and Hub are optional.

## Plugin status

Open Plugins with `/strain deps` to see which helpers are loaded and which features need them. Emerald rows show loaded plugins. Red rows name a missing or disabled requirement. Optional helpers stay neutral.

Sonar is required for Sonar catch-up or manual S-rank reports when selected. HuntAlerts supplies automatic announcements when auto-join is active. Neither feed blocks local riding or recovery. A loaded BossMod that does not answer still shows its readiness warning.

The page refreshes on plugin changes. Saved settings, history and the conductor selection carry forward.

## Direct flights and detours · 0.1.0.20

Sentinel Train 0.1.0.20 compares a direct flight with the remaining distance from an attuned aetheryte, including known climbs. A shortcut must save more than 300 yalms, or 360 when already mounted. Train checks again before casting. Entering a zone or switching instances no longer triggers a second optional hop.

For a detour, Train waits in place for the next verified call. A conductor can say “skip my next flag” or “next link is a detour” without canceling the current destination. The warning covers one stop and its duplicate posts. A valid same-map call can still proceed without a Sonar or Faloop response. The three-second review for zone changes still applies.

These English direction checks run locally. They can miss ambiguous or unannounced changes.

## Obsidian shield · 0.1.0.19

Sentinel Train 0.1.0.19 updates the installer and bundled icon to the shared Obsidian shield. Existing preferences and gameplay behavior are unchanged.

## Local diagnostics · 0.1.0.18

Sentinel Train 0.1.0.18 reports conductor link decisions, travel outcomes, recovery and ride state changes to optional local Sentinel listeners. Sentinel Goals counts an A rank only when the ride grants A-rank credit. No conductor names, chat, player information, targets or coordinates are sent.

## Modern 3 / Obsidian · 0.1.0.17

Sentinel Train 0.1.0.17 adds Modern 3 / Obsidian to Settings → General. New installations open in Obsidian. Existing themes and light mode preferences are preserved. Modern 2 and all Glasswork themes remain available.

Adjust the Obsidian text size and sidebar from the same panel. The live ride controls, compact ride details and navigation alerts are still available. This release keeps the 0.1.0.16 teleport and warning checks.

## Teleport safeguards · 0.1.0.16

Sentinel Train 0.1.0.16 checks conductor links before changing maps. Same-map flags keep their immediate departure. A zone change gets a three-second correction window from the time the link was posted. Time spent fighting or waiting on the speaker already counts.

Train stays in the current zone for S-rank detours, links outside the announced expansions, and explicit conductor warnings. The full advertised route counts on double and triple trains. Manual rides without a listing still use the conductor, spawn and warning checks.

Two different players warning about the pending link in enabled local hunt chat can also stop that teleport. Repeating a warning in multiple channels counts once. Other players cannot select a destination. Train continues listening for a corrected call. The same review applies to party teleport offers.

These checks recognize specific English phrases and cannot determine intent. A plausible in-route decoy without warnings may still pass. An open Faloop timer alone never confirms a pin.

## Conductor links · 0.1.0.15

Sentinel Train 0.1.0.15 starts travel on a verified conductor’s valid map link, including a plain Living Memory pin with no rank or special wording. The rider no longer waits at the aetheryte for Sonar. Your configured movement delays and teleport choices still apply.

With **Check shared spawns on approach** enabled, Train checks an unlabelled shared A/S point while travelling. If still uncertain about 70 yalms out, it allows up to four seconds for identification. If the spot stays unconfirmed, Train holds back for the next link. S warnings, withdrawn links and dead marks still override travel. Combat still requires a local live A rank at 95% HP or below.

**Settings → Feed → Catch up with Faloop** also checks recent resets in the background on announced rides, at most once every 30 seconds. A recent reset can rule out a named mark. An unnamed pin needs recent resets for every known A rank on that map in the same world and instance. An open timer alone cannot identify a live mark. A verified link can proceed even when Faloop is unavailable.

## Late joins and travel · 0.1.0.14

Sentinel Train 0.1.0.14 checks recent A-rank resets on Faloop for late rides. Before leaving for the advertised start, Train looks for a newer listening map on the same world and announced route. A verified conductor link takes priority.

**Settings → Feed → Catch up with Faloop** is on by default. The guest lookup requests the train’s data center at most once every 30 seconds while searching, starting 30 seconds after the earliest listed departure. No account is needed. The Train tab shows the last check under **A-rank reports**. If no recent match is available, Sonar and the listed start still work.

Train recognizes “The train is headed to…” and similar directions. A verified conductor’s reviewed next-mark call can proceed without waiting for Sonar at a shared spawn. The tolerance for conductor stops is now 40 yalms. Ordinary unverified links keep the eight-yalm limit. S-rank warnings, withdrawals and dead marks still take priority.

Train starts mounting on arrival, takes off before short flag trips where flight is available, and can dismount directly over safe ground. Landing can begin during the wait for a pull. An A rank must still be alive and at or below 95% HP before Train attacks.

**Plugins** offers **Open** and **Settings** when the helper provides both. Sonar opens with `/sonar` and its settings with `/sonarconfig`.

Faloop resets are map hints. Train matches the reset time to the active listing, ignores reports older than four minutes and checks for recent resets in the background on conductor links. The request uses an in-memory guest session. World and mark matching run locally. A recent report in the zone where a rider heard an explicit train direction can help identify the speaker. A report by itself cannot supply a flag, select a combat target, confirm personal credit or trigger Return.

## Combined trains and auto-join · 0.1.0.13

Sentinel Train 0.1.0.13 checks every expansion in a HuntAlerts train announcement. With only Shadowbringers selected, a solo ShB train, an EW + ShB double or a DT + EW + ShB triple qualifies in any order. A train limited to EW and DT stays manual. Snooze, suspension, data center and travel rules still apply.

Selection controls boarding. Train follows the verified conductor through the full run, including the other announced expansions. Sonar catch-up uses the latest matching A-rank death across that route. The train list shows the combination, and hovering over **Ride** explains the auto-join decision.

Ul'dah standby now checks the aetheryte on the map and yields to the next queued train. This update includes the final-mark and Sonar fixes from 0.1.0.12.

## Final stops and Sonar setup · 0.1.0.12

Sentinel Train 0.1.0.12 fixes a missed final stop at the Ondo Cups in the Tempest. Train measures aetheryte arrivals horizontally. The earlier 45-second wait at a crystal was replaced by an on-approach check in 0.1.0.15.

An identified conductor can announce **Last mark** or **Final mark** on a link or within 45 seconds of their latest link. A thank-you can still start the normal end-of-train countdown. S-rank warnings, withdrawals, dead marks and map checks still take priority.

**Plugins** (`/strain deps`) shows Sonar’s status, installed version and the latest A-rank chat status. Sonar supplies regional chat reports. Local riding and knockout recovery still work independently. Use **Settings** to open **Hunts → Chat Reports Configuration**, turn on **Show reports in game chat** and **Show death reports**, and select **Echo**. Set the desired expansions to **Region** under hunt notifications.

## Conductor links and knockout recovery · 0.1.0.11

Sentinel Train 0.1.0.11 follows reviewed “Next Mark” calls from an identified conductor within 32 yalms of a known A-rank spawn. S-rank warnings, withdrawn flags, map checks and the 95% combat threshold still apply. Changing the conductor while paused now takes effect on resume.

A knockout stops combat and movement. Train accepts Raise whether solo or in a party and waits for evidence that the current mark died before allowing Return. It keeps the next valid flag through revival and loading. With no flag it stays in Shout range until a Raise, the next stop or the end of the train.

Open **A-rank death reports** in `/strain` to see local deaths observed during a ride and regional Sonar reports. For regional deaths open `/sonarconfig` → **Hunts → Chat Reports Configuration**, enable **Show reports in game chat** and **Show death reports**, and select **Echo**. Region controls coverage separately.

A known conductor’s explicit **Next Mark** direction counts as an A call at a shared spawn. Plain links now use **Check shared spawns on approach**. An unrecognized sender needs independent evidence. An explicit next-mark call with a matching live A or recent Sonar Echo A sighting can now qualify. Ordinary unverified links retain the eight-yalm limit. A nearby S or death warning takes priority.

A Raise during combat resumes only the original eligible actor. A disappearing actor, a timeout or a link alone cannot establish death. After a confirmed kill, Train reserves two seconds for rewards and gives a pending Raise priority. Once a reviewed next flag is ready it can Return and teleport itself after loading. At a confirmed end it gives Raise five seconds. Without a link or end signal, the ride's quiet limit bounds the wait after death. **Stop** cancels recovery. An unconfirmed death may need manual recovery.

Local reports require a witnessed death and stay separate from credit. Sonar catch-up uses Echo reports. Entries use the first receipt time in UTC. A second source for the same world, zone, instance and mark updates the source label.

## Updating while logged in · 0.1.0.10

Sentinel Train now loads while you are already logged in. Character checks, saved travel and the optional Train window wait for a game frame with a valid player and world.

Train rechecks the destination before a teleport or instance switch. A conductor link or a newer matching Sonar report can cancel an obsolete move. A new ride waits for travel helpers to be idle.

Finish any active data center transfer before updating. Older pending journeys without a character ID are discarded. Your settings and ride history are preserved.

Use `/strain` to open Train and `/strain deps` to check helpers. For catch-up, enable A-rank death reports in Sonar Echo and **Catch up with Sonar** in Train. Manual **Ride** works with auto-join off.

## Ride checks in 0.1.0.9

Auto-join keeps the newest eligible train while travel is blocked. Stop dismisses the current queue until a new announcement. Sonar rechecks the latest matching A-rank death before teleporting and gives conductor links priority.

Withdrawals and S-rank detours no longer count toward identifying a conductor. Instance corrections keep the reviewed link, and the rider verifies the destination before approaching. Combat checks the same live A rank at or below 95% HP and leaves other BossMod presets alone during cleanup.

Pausing preserves flag progress. A saved train transfer can resume only on the same character while the listing is valid. Finish any active transfer before updating. Older saves without a character ID are discarded.

For catch-up, enable **A-rank death messages** in Sonar Echo and **Catch up with Sonar** in Sentinel Train. Sonar reports select a listening map only. They cannot identify the party that killed a mark.

## Newest train and Sonar catch-up in 0.1.0.8

Auto-join keeps the most recently posted train that passes the expansion, world and travel rules. An announcement from three minutes ago takes priority over one from twelve minutes ago, even if the older train departs later. Duplicate updates to a listing retain its original posting time. Superseded listings remain available for a deliberate **Ride** click. Searches end 20 minutes after the announced departure, or after the post when no departure was given. The cross-data-center minimum lead time still applies.

While searching automatically, a newer eligible post takes over at a safe break in travel. Once a conductor link is accepted, that ride continues and the newest eligible announcement is shown as **Next train**. Manual rides keep the selected train. The manual first-flag timeout can end a search sooner.

**Settings → Feed → Catch up with Sonar** defaults to on. Enable A-rank death messages in Sonar with in-game chat output set to Echo. The rider uses the announced start unless a matching death was received since the earliest departure on the same world and expansion. If neither a start nor a death is available, the rider listens on the destination world. Until the first verified conductor stop, newer matching deaths can move the search to another map. Repeated reports do not refresh a kill. A different instance is used only when explicitly reported and the current instance is known.

Only reports received while the plugin is running are available. The regional report history may include other output channels. A death can belong to an unrelated party, and Sonar chat supplies neither a server kill time nor a train identifier. Catch-up uses only the map and optional instance. Spawn checks, conductor verification, S-rank holds and combat checks still apply.

## Rider safeguards in 0.1.0.7

**Train → A and S rank spawn locations** lists the bundled Hunt Helper points for 47 zones. The list shows possible spawn sites. A listed coordinate does not establish that a particular enemy is alive. The rider compares the original map payload in world X/Z against the nearest point for each rank using an eight-yalm radius.

- A manual or announced conductor must match both name and home world. An announcement without a home world assumes the train world. For a visitor, set the correct `First Last@World` manually. An unnamed train needs a separate instruction plus a valid stop or two distinct plausible stops from the same player. Repeats, changes to the instance number alone and a name in the first link are insufficient.
- A verified conductor’s same-map flags can start travel on the next update. Cross-map flags, other speakers and knockout recovery retain the three-second correction window. English warnings from the same speaker such as “wrong link” and “ignore the next link” can withdraw a post or skip the next one. These checks cannot verify someone's intent. Unmatched party teleports require manual review. Queued stops expire after two minutes unless you set a longer late-join window.
- S detours stay in the current zone. Train can park at an attuned aetheryte on that same map while waiting for the next link. With **Settings → Ride → Check shared spawns on approach** enabled, an unlabelled shared point is checked on the way. An A call, a local A sighting or a matching Sonar report can confirm it. After four seconds near an unresolved pin the rider waits for a new link. Turning this off allows unconfirmed shared stops. Explicit S warnings still override the trip.
- For optional corroboration, enable A and S hunt reports and death messages in Sonar with in-game chat output set to Echo. Only matching world, territory, map, instance and nearby coordinates received within 90 seconds are used. Sonar does not give the original observation time in chat. Death reports veto a stop. The external feed cannot start a ride or grant credit.
- Train combat requires the local A to be alive and at or below 95% HP. The pull timer gives up, even with the old wait setting off. Warrior and Marauder request one Tomahawk per target and use BossMod for dodging. Enable the rotation-after-tag option for a full rotation afterward. Other jobs keep their selected combat mode. Only run one controller. Independent plugins can still move or attack on their own.
- **Settings → Ride → When the ride ends → Return to Ul'dah and wait** remains optional. Another eligible auto-join takes priority. Manual Stop does not trigger standby.

## Changes in 0.1.0.3

Click **Ride** on a listed train to travel to its world and catch up. Ride and movement tasks now resume on the game thread after waiting for a frame. Version 0.1.0.8 replaces the estimated route with Sonar map updates.

If another workflow blocks a start, the chat message and ride log identify the blocker.

## Changes in 0.1.0.2

Select **Settings → Ride → When the ride ends → Return to Ul'dah and wait** to park at the main Ul'dah aetheryte on the current world after a completed ride. With auto-join enabled, a train that passes your feed rules takes priority. Your existing after-ride selection carries forward.

Feed and Party settings now focus on joining trains. Riders can still follow conductor flags, preview and join a Party Finder listing, and accept invitations. Manual spending breaks are available under Upkeep during a ride.

## Changes in 0.1.0.1

Sentinel Train now identifies unnamed conductors using train instructions, local A-rank names and distinct flags near known spawns. Staging calls, questions and repeated flags do not count as separate stops. Named and manually selected conductors keep their original flags.

On arrival the rider prioritizes the sighted mark over incidental aggro. It checks the exact target and BossMod's rotation during the opening, with bounded recovery when other players are already damaging the mark. The ride log records the evidence and combat status for testing.

## Changes in 0.1.0.0

The fork has its own settings, commands, icon and combat preset, a Sentinel Modern theme, and optional Hub health and diagnostics. The Train page lists recent regional A-rank death notifications delivered by Sonar, including during a ride. The timestamp records when the client received a report. The in-game chat notification supplies neither a server kill time nor proof of a particular train’s progress.

The task scheduler and movement adapter are independently implemented. Travel uses MappingTheRealm, Lifestream and the existing train controller. BossMod or a compatible fork provides combat, HuntAlerts supplies train announcements, and Sonar provides regional chat reports. Faloop supplies optional guest catch-up and recent reset data. Run a single hunt controller at a time.

The complete corresponding release source and build instructions accompany published builds. The original baseline is available at [GitLab commit d1cc04c](https://gitlab.com/grindless/ffxiv-autohunttrain/-/commit/d1cc04ccbd7e3233443e26695e079d3b7eeb7551). See [license](LICENSE.md), [attribution](NOTICE), [naming policy](TRADEMARK.md) and [third-party notices](THIRD-PARTY-NOTICES.md).

## Install and build

For installation, enable the [Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) and search for **Sentinel Train** in `/xlplugins`. Open `/strain deps` to see the ride helpers.

For a Windows source build, clone recursively, install .NET SDK 10.0.403 and the API 15.0.4.2 developer references. Run `.github/scripts/Prepare-SentinelCore.ps1`, `dotnet restore SentinelTrain.sln --locked-mode` and `dotnet build SentinelTrain.sln -c Release --no-restore`. The Actions workflow pins the exact Dalamud download. The source ZIP also includes the pinned ECommons submodule and sources for the bundled Core and Glasswork libraries.

### Rebuild a specific version

Use Git, PowerShell 7 and the pinned Windows SDK and references above. For example, to reproduce this release from the public tag, run the following commands in PowerShell.

```powershell
git clone --recurse-submodules --branch v0.1.0.25 https://github.com/MarshalTitan/SentinelTrain-Releases.git
Set-Location SentinelTrain-Releases
./.github/scripts/Verify-Source.ps1
./.github/scripts/Prepare-SentinelCore.ps1
dotnet restore SentinelTrain.sln --locked-mode
./.github/scripts/Prepare-SentinelCore.ps1 -VerifyOnly -AssetsPath AutoHuntTrain/obj/project.assets.json
dotnet build SentinelTrain.sln -c Release --no-restore
dotnet test tests/CommunityFollowups/CommunityFollowups.csproj -c Release --no-build
foreach ($name in 'InstanceCalls', 'MarkLanding', 'RelayTemplate') {
    dotnet run --project "tests/$name/$name.csproj" -c Release
    if ($LASTEXITCODE) { throw "Check failed for $name" }
}
```

Use the attached source ZIP for an export with dependency sources. GitHub's automatic source snapshot omits submodule contents. The manual checkout validation above requires Git metadata. The ordinary build and tests also work from the complete source export. Compilation requires the pinned public packages and .NET references. Reproducing the code and dependency inputs does not guarantee identical ZIP timestamps.

### Release requirements

Commit implementation, tests, build scripts, dependency pins, attributed resources and the new version together. Run the Windows validation and packaging jobs on a `work/` branch. Publish the same tree from `main` after review. Verify both release ZIPs, compare `SOURCE_COMMIT.txt` to the tag, and only then advance `repo.json` and the central catalog. Preserve every existing tag. Keep local configurations, logs, personal screenshots and credentials out of the repository and both archives.

## 0.1.1.3 · Appearance

The waypoint arrow now follows the same Hub theme override as the train window. Independent theme selection remains available.
