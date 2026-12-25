using System.Collections.Generic;

namespace GalaxyEggbert.Game;

/// <summary>What the training worlds (11 to 14) say to the player, by the place and what he has done.</summary>
public static partial class TrainingHints
{
    // A gate of zero and more is the number of treasures collected.
    private const int kGateAlways = -1, kGateNoVehicle = -2, kGateAnyVehicle = -3, kGateNoDynamite = -4, kGateHasDynamite = -5;

    private sealed record Record(int ColMin, int ColMax, int RowMin, int RowMax, int Gate, string[] Text, string[] AccelText);

    private static Record[] Table(int mission) => mission switch
    {
        11 => kTraining1,
        12 => kTraining2,
        13 => kTraining3,
        14 => kTraining4,
        _ => [],
    };

    private static string Text(Record record, bool accel) => (accel ? record.AccelText : record.Text)[(int)Localization.CurrentLanguage()];

    private static bool GateOpen(int gate, int treasuresCollected, bool inAnyVehicle, bool hasDynamite) => gate switch
    {
        >= 0 => treasuresCollected == gate,
        kGateNoVehicle => !inAnyVehicle,
        kGateAnyVehicle => inAnyVehicle,
        kGateNoDynamite => !hasDynamite,
        kGateHasDynamite => hasDynamite,
        _ => true,
    };

    /// <summary>Empty when there is none.</summary>
    public static string Find(int mission, int gridX, int gridZ, int treasuresCollected, bool inAnyVehicle, bool hasDynamite, bool accelerometer = false)
    {
        foreach (var record in Table(mission))
            if (gridX >= record.ColMin && gridX <= record.ColMax && gridZ >= record.RowMin && gridZ <= record.RowMax &&
                GateOpen(record.Gate, treasuresCollected, inAnyVehicle, hasDynamite)) return Text(record, accelerometer);
        return "";
    }

    /// <summary>In a world with its own zones of hints.</summary>
    public static string FindInZones(int mission, List<HintZoneRecord> zones, int gridX, int gridY, int gridZ, int treasuresCollected,
        bool inAnyVehicle, bool hasDynamite, bool accelerometer = false)
    {
        var table = Table(mission);
        for (int index = 0; index < table.Length; ++index)
            if (zones.Exists(zone => zone.RecordIndex == index && zone.Contains(gridX, gridY, gridZ)) &&
                GateOpen(table[index].Gate, treasuresCollected, inAnyVehicle, hasDynamite)) return Text(table[index], accelerometer);
        return "";
    }
}
