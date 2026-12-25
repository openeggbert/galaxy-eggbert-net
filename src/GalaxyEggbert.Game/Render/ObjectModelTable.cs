using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace GalaxyEggbert.Game;

/// <summary>How a model stands for one picture.</summary>
public sealed class ObjectModelPose
{
    public int Model = -1;
    public float Seconds;
    /// <summary>1: turned over left to right, 2: upside down.</summary>
    public int Mirror;
    public float YawDegrees;
    /// <summary>0: the usual 64.</summary>
    public int IconPixels;
    public int OffsetX;
    public int OffsetY;
}

/// <summary>Which model's frame is drawn for which picture of the sheets (the models' icons.txt).</summary>
public sealed class ObjectModelTable
{
    /// <summary>A turned over picture is a texel aside.</summary>
    public const float kFlipShift = 1.0f / 64.0f;

    private readonly Dictionary<(ObjectTextureSource, int), ObjectModelPose> poses_ = [];

    public int Count => poses_.Count;

    public static bool ParseSheet(string name, out ObjectTextureSource sheet)
    {
        (bool known, sheet) = name switch
        {
            "element" => (true, ObjectTextureSource.Element),
            "object-m" => (true, ObjectTextureSource.ObjectM),
            "explo" => (true, ObjectTextureSource.Explo),
            "blupi" => (true, ObjectTextureSource.Blupi),
            "blupi1" => (true, ObjectTextureSource.Blupi1),
            _ => (false, default),
        };
        return known;
    }

    private static bool Whole(string word, out int value) => int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    private static bool Real(string word, out float value) => float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    /// <summary>Reads a model's icons.txt; false with the line at the first bad one.</summary>
    public bool AddModel(int model, TextReader iconsTxt, out string error)
    {
        error = "";
        while (iconsTxt.ReadLine() is { } line)
        {
            var words = line.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            var pose = new ObjectModelPose { Model = model };
            if (words[0] != "icon" || words.Length < 6 || !ParseSheet(words[1], out var sheet) || !Whole(words[2], out int icon) ||
                !Real(words[3], out pose.Seconds) || !Whole(words[4], out pose.Mirror) || !Real(words[5], out pose.YawDegrees) ||
                icon < 0 || pose.Seconds < 0.0f || pose.Mirror < 0 || pose.Mirror > 2)
            {
                error = line;
                return false;
            }
            // The likeness that was measured (not used here), the picture's size and its offset.
            if (words.Length > 7 && Real(words[6], out _) && Whole(words[7], out int pixels) && pixels > 0)
            {
                pose.IconPixels = pixels;
                if (words.Length > 9 && Whole(words[8], out int dx) && Whole(words[9], out int dy))
                {
                    pose.OffsetX = dx;
                    pose.OffsetY = dy;
                }
            }
            poses_[(sheet, icon)] = pose;
        }
        return true;
    }

    public ObjectModelPose? Find(ObjectTextureSource sheet, int icon) => poses_.GetValueOrDefault((sheet, icon));
}
