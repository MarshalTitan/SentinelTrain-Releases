# Sentinel Train

Sentinel Train is an independent Dalamud API 15 hunt-train plugin maintained by MarshalTitan. Open the Train window with `/strain` and settings with `/strain config`.

Based on Auto Hunt Train by XeldarAlz  
https://gitlab.com/grindless/ffxiv-autohunttrain

## Changes in 0.1.0.3

Click **Ride** on a listed train to travel to its world and catch up. Ride and movement tasks now resume on the game thread after waiting for a frame. For a train already marked in progress, a known departure time guides the route estimate. If the post omitted the departure time, the rider starts listening from the first zone on the known route and checks subsequent zones while the listing is current.

If another workflow blocks a start, the chat message and ride log identify the blocker.

## Changes in 0.1.0.2

Select **Settings → Ride → When the ride ends → Return to Ul'dah and wait** to park at the main Ul'dah aetheryte on the current world after a completed ride. With auto-join enabled, a train that passes your feed rules takes priority. Your existing after-ride selection carries forward.

Feed and Party settings now focus on joining trains. Riders can still follow conductor flags, preview and join a Party Finder listing, and accept invitations. Manual spending breaks are available under Upkeep during a ride.

## Changes in 0.1.0.1

Sentinel Train now identifies unnamed conductors using train instructions, local A-rank names and distinct flags near known spawns. Staging calls, questions and repeated flags do not count as separate stops. Named and manually selected conductors keep their original flags.

On arrival the rider prioritizes the sighted mark over incidental aggro. It checks the exact target and BossMod's rotation during the opening, with bounded recovery when other players are already damaging the mark. The ride log records the evidence and combat status for testing.

## Changes in 0.1.0.0

The fork has its own settings, commands, icon and combat preset, a Sentinel Modern theme, and optional Hub health and diagnostics. The Train page lists recent regional A-rank death notifications delivered by Sonar, including during a ride. The timestamp records when the client received a report. The in-game chat notification supplies neither a server kill time nor proof of a particular train’s progress.

The task scheduler and movement adapter are independently implemented. Travel uses vnavmesh, Lifestream and the existing train controller. BossMod or a compatible fork provides combat, HuntAlerts supplies train announcements, and Sonar supplies optional reports. Run a single hunt controller at a time. The queue and automatic mid-train catch-up are planned work.

The complete corresponding release source and build instructions accompany published builds. The original baseline is available at [GitLab commit d1cc04c](https://gitlab.com/grindless/ffxiv-autohunttrain/-/commit/d1cc04ccbd7e3233443e26695e079d3b7eeb7551). See [license](LICENSE.md), [attribution](NOTICE), [naming policy](TRADEMARK.md) and [third-party notices](THIRD-PARTY-NOTICES.md).

## Install and build

For installation, enable the [Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) and search for **Sentinel Train** in `/xlplugins`. Open `/strain deps` to see the ride helpers.

For a Windows source build, clone recursively, install .NET SDK 10.0.403 and the API 15.0.4.2 developer references. Run `.github/scripts/Prepare-SentinelCore.ps1`, `dotnet restore SentinelTrain.sln --locked-mode` and `dotnet build SentinelTrain.sln -c Release --no-restore`. The Actions workflow pins the exact Dalamud download. The source ZIP also includes the pinned ECommons submodule and sources for the bundled Core and Glasswork libraries.
