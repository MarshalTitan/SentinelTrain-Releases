using System.Numerics;
using AutoHuntTrain.Core.Ipc;
using AutoHuntTrain.Core.Tasks;
using ECommons.DalamudServices;

const float StandOff = 12f;
const float SeededGroundY = -93f;
var markFloor = new Vector3(0f, 17f, 0f);

void Check(bool condition, string name)
{
    if (!condition)
    {
        throw new Exception(name);
    }

    Console.WriteLine($"PASS: {name}");
}

TestRide Reset(float islandRadius, bool seededIsland, Vector3 character)
{
    var navmesh = TrainNavigation.Instance;
    navmesh.IslandRadius = islandRadius;
    navmesh.SeededIsland = seededIsland;
    navmesh.SeededFloorY = SeededGroundY;
    Svc.Objects.LocalPlayer = new() { Position = character };
    Svc.Condition.Mounted = true;
    Svc.Condition.InFlight = true;
    return new();
}

var overIsland = new Vector3(30f, 25f, 0f);

var ride = Reset(islandRadius: 60f, seededIsland: false, overIsland);
Check(await ride.Land(markFloor, StandOff), "a mark on an unseeded island is landed beside");
Check(ride.Flights.Count == 1 && ride.Flights[0].Y == markFloor.Y, "the landing aims at the island's floor, not the seeded floor a hundred metres below");

ride = Reset(islandRadius: 60f, seededIsland: true, overIsland);
Check(await ride.Land(markFloor, StandOff), "a mark on seeded ground is landed beside");
Check(ride.Flights.Count == 1 && ride.Flights[0].Y == markFloor.Y, "seeded ground on the mark's level is still the first choice");

ride = Reset(islandRadius: 0f, seededIsland: false, overIsland);
Check(await ride.Land(markFloor, StandOff), "with no floor on the mark's level the landing still happens");
Check(ride.Flights.Count == 1 && ride.Flights[0].Y == SeededGroundY, "with no floor on the mark's level the seeded floor below is the fallback");

ride = Reset(islandRadius: 60f, seededIsland: false, overIsland);
ride.LandsOnAttempt = 2;
Check(await ride.Land(markFloor, StandOff), "a landing that fails once tries the next spot");
Check(ride.Flights.Count == 2 && ride.Flights[0].Y == markFloor.Y && ride.Flights[1].Y == markFloor.Y, "the next spot is on the island as well");

var nearEdge = markFloor with { X = 10f };
ride = Reset(islandRadius: 15f, seededIsland: false, new Vector3(40f, 25f, 0f));
ride.LandsOnAttempt = 3;
Check(await ride.Land(nearEdge, StandOff), "a mark near the island's edge is landed beside");
Check(ride.Flights.Count == 3 && ride.Flights.TrueForAll(spot => spot.Y == markFloor.Y), "spots on the island come before the ground below it, even where the ground lies nearer the character");

ride = Reset(islandRadius: 60f, seededIsland: false, overIsland);
var overhead = new Vector3(0f, 40f, 0f);
Check(await ride.Land(overhead, 0f), "a landing on the spot still lands");
Check(ride.Flights.Count == 1 && ride.Flights[0].Y == SeededGroundY, "a landing on the spot keeps the seeded floor first, as before");

ride = Reset(islandRadius: 60f, seededIsland: false, overIsland);
TrainNavigation.Instance.SeededFloorY = 1000f;
Check(await ride.Land(markFloor, StandOff), "with no seeded floor anywhere the landing still happens");
Check(ride.Flights.Count == 1 && ride.Flights[0].Y == markFloor.Y, "with no seeded floor anywhere any floor is taken, as before");

ride = Reset(60, true, new Vector3(13, 20, 0));
Check(await ride.Land(markFloor, StandOff, true) && ride.Direct && ride.Flights.Count == 0,
    "a rider already above a safe stand-off lands before the pull without a second flight");
ride = Reset(60, true, new Vector3(13, 20, 0));
Check(await ride.Land(new Vector3(13, 20, 0), 0) && ride.Direct && ride.Flights.Count == 0,
    "a safe S-rank staging floor permits immediate descent");
ride = Reset(60, false, new Vector3(13, 20, 0));
Check(!await ride.Land(markFloor, StandOff, true) && Svc.Condition.Mounted && ride.Flights.Count == 0,
    "a lower layer cannot trigger a pre-pull descent");
ride = Reset(60, true, new Vector3(1, 20, 0));
Check(!await ride.Land(markFloor, StandOff, true) && Svc.Condition.Mounted,
    "no early descent onto the mark itself");
ride = Reset(60, true, new Vector3(13, 60, 0));
Check(!await ride.Land(markFloor, StandOff, true) && Svc.Condition.Mounted,
    "high approaches still use the checked landing route");
Console.WriteLine("All mark landing checks passed.");
