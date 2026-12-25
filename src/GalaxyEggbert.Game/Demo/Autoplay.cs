using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GalaxyEggbert.Def;

namespace GalaxyEggbert.Game;

/// <summary>What a script sees of the game in a tick.</summary>
public sealed class AutoplayState
{
    public int Tick;
    public float X, Y, Z, YawDegrees;
    public bool OnGround, Dead, Ghost;
    public int Anim, SwitchPresses, SawsTurning;
    public bool ExitReached;
    public int Blitz, Temp, Crush;
    public GamePhase Phase = GamePhase.None;
    public int Mission, Treasures, Eggs, Lives, Keys, Dynamite, Vehicle, Power, NetPaused, NetPlayers;
    public List<Float3> Lifts = [], Crates = [], Enemies = [];
}

/// <summary>The keys a script holds in a tick.</summary>
public struct AutoplayKeys
{
    public bool Up, Down, Left, Right, Jump, Action, Crouch, LookUp, Fire, Pause, CheatKeyboard, Confirm, Step, Pointer, PointerDown;
    public int PointerX, PointerY;
    public char Letter;

    internal bool Set(string name)
    {
        switch (name)
        {
            case "up": Up = true; break;
            case "down": Down = true; break;
            case "left": Left = true; break;
            case "right": Right = true; break;
            case "jump": Jump = true; break;
            case "action": Action = true; break;
            case "crouch": Crouch = true; break;
            case "lookup": LookUp = true; break;
            case "fire": Fire = true; break;
            case "lt": CheatKeyboard = true; break;
            case "confirm": Confirm = true; break;
            case "pause": Pause = true; break;
            case "step": Step = true; break;
            default: return false;
        }
        return true;
    }
}

/// <summary>Plays the game from a script (tests/autoplay) and says what happened.</summary>
public sealed class Autoplay
{
    private enum Kind { Wait, Hold, Type, Face, Go, Until, Lift, Crate, Clear, Near, Expect, Log, Trace, Shots, Mortal, Wander, Hash, Say, End }
    private enum Field
    {
        X, Y, Z, Yaw, Tick, MissionTick, Mission, Treasures, Eggs, Lives, Keys, Dynamite, Vehicle, Ground, Dead, Ghost, Anim, Exit, Blitz, Temp,
        Crush, Switches, Saws, Phase, Power, NetPause, NetPlayers,
    }
    private enum Op { Eq, Ne, Lt, Le, Gt, Ge }

    private struct Condition()
    {
        public Field Field = Field.Tick;
        public Op Op = Op.Ge;
        public float Value = 0.0f;
    }

    private sealed class Command
    {
        public Kind Kind;
        public int Line;
        public string Source = "", Text = "", TypedWord = "";
        public int Ticks;
        public AutoplayKeys Keys;
        public float X, Y, Z, Yaw, JumpAt = -1.0f;
        public bool Fly;
        public float Radius;
        public char Lane;
        public float Tolerance = 0.25f;
        public uint Seed = 1;
        public Condition Condition = new();
        public bool HasCondition;
        public string Where => (Source.Length == 0 ? "line " : Source + ":") + Std.ToString(Line);
    }

    private const int kDefaultMaxTicks = 1800;
    private const int kJumpTicks = 6;
    private const float kFaceToleranceDegrees = 1.5f;
    private const float kWalkConeDegrees = 30.0f;
    private const float kSteerDeadZoneDegrees = 2.0f;
    private const float kSteerRadius = 0.15f;
    private const int kPositionEveryTicks = 60;
    private static readonly string[] kPhaseNames =
        ["None", "First", "Wait", "Init", "Play", "Pause", "Lost", "Win", "Trial", "MainSetup", "PlaySetup", "Resume", "Ranking", "Editor"];
    private static readonly string[] kVehicles = ["none", "helicopter", "jeep", "tank", "skateboard", "overcraft"];
    private static readonly Dictionary<string, Field> kFields = new()
    {
        ["x"] = Field.X, ["y"] = Field.Y, ["z"] = Field.Z, ["yaw"] = Field.Yaw, ["tick"] = Field.Tick, ["mtick"] = Field.MissionTick,
        ["mission"] = Field.Mission, ["treasures"] = Field.Treasures, ["eggs"] = Field.Eggs, ["lives"] = Field.Lives, ["keys"] = Field.Keys,
        ["dynamite"] = Field.Dynamite, ["vehicle"] = Field.Vehicle, ["ghost"] = Field.Ghost, ["anim"] = Field.Anim, ["ground"] = Field.Ground,
        ["dead"] = Field.Dead, ["exit"] = Field.Exit, ["blitz"] = Field.Blitz, ["temp"] = Field.Temp, ["crush"] = Field.Crush,
        ["switches"] = Field.Switches, ["saws"] = Field.Saws, ["phase"] = Field.Phase, ["power"] = Field.Power, ["netpause"] = Field.NetPause,
        ["netplayers"] = Field.NetPlayers,
    };
    private static readonly Dictionary<string, Op> kOps = new()
    {
        ["="] = Op.Eq, ["!="] = Op.Ne, ["<"] = Op.Lt, ["<="] = Op.Le, [">"] = Op.Gt, [">="] = Op.Ge,
    };

    private readonly List<Command> commands_ = [];
    private readonly StringBuilder log_ = new();
    private int current_, commandStartTick_ = -1, missionStartTick_, jumpTicksLeft_, traceTicksLeft_, shotTicksLeft_;
    private bool hashWanted_;
    private string said_ = "";
    private uint wanderState_ = 1;
    private AutoplayKeys wanderKeys_;
    private int wanderChangeTick_;
    private bool jumped_;
    private float goLastX_, goLastZ_, goLastYaw_, goLastY_;
    private int goStillTicks_, failures_;
    private bool havePrevious_, mortal_;
    private List<Float3> crateRest_ = [];
    private AutoplayState previous_ = new();

    public bool Finished { get; private set; }
    public bool Passed => Finished && failures_ == 0;
    public bool WantsShot => shotTicksLeft_ > 0;
    public bool TakeHashRequest() => Std.Exchange(ref hashWanted_, false);
    public string TakeSayRequest() => Std.Exchange(ref said_, "");

    public string TakeLog()
    {
        string log = log_.ToString();
        log_.Clear();
        return log;
    }

    private static string PhaseName(GamePhase phase) => (int)phase is >= 0 and var i && i < kPhaseNames.Length ? kPhaseNames[i] : "?";

    private static float WrapDegrees(float degrees)
    {
        degrees = Std.Fmod(degrees + 180.0f, 360.0f);
        if (degrees < 0.0f) degrees += 360.0f;
        return degrees - 180.0f;
    }

    /// <summary>What is wrong with the script, null when nothing is.</summary>
    public string? Parse(string text)
    {
        commands_.Clear();
        return ParseInto(text, "", Directory.GetCurrentDirectory(), 0);
    }

    public string? Load(string path)
    {
        commands_.Clear();
        if (!File.Exists(path)) return "cannot read " + path;
        return ParseInto(File.ReadAllText(path), Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", 0);
    }

    private static bool ReadCondition(TextScanner words, ref Condition condition)
    {
        if (!words.Word(out string field) || !words.Word(out string op) || !words.Word(out string value)) return false;
        if (!kFields.TryGetValue(field, out condition.Field) || !kOps.TryGetValue(op, out condition.Op)) return false;
        if (condition.Field != Field.Phase) return new TextScanner(value).Float(out condition.Value);
        int phase = Array.IndexOf(kPhaseNames, value);
        condition.Value = phase;
        return phase >= 0;
    }

    /// <summary>jump D, tol T, max N, until COND, with KEY, lane x|z</summary>
    private static bool ReadOptions(TextScanner words, Command command, bool allowGo)
    {
        while (words.Word(out string option))
        {
            if (allowGo && option == "with")
            {
                if (!words.Word(out string key) || !command.Keys.Set(key)) return false;
            }
            else if (option == "lane")
            {
                if (!words.Word(out string axis) || axis is not ("x" or "z") || command.Kind is not (Kind.Clear or Kind.Near)) return false;
                command.Lane = axis[0];
            }
            else if (allowGo && option == "until")
            {
                command.HasCondition = true;
                if (!ReadCondition(words, ref command.Condition)) return false;
            }
            else
            {
                if (!words.Float(out float value)) return false;
                if (option == "max") command.Ticks = (int)value;
                else if (allowGo && option == "jump") command.JumpAt = value;
                else if ((allowGo || command.Kind == Kind.Crate) && option == "tol") command.Tolerance = value;
                else return false;
            }
        }
        return true;
    }

    private static bool ReadTicks(TextScanner words, Command command) => words.Int(out command.Ticks) && command.Ticks > 0;
    private static bool ReadPlace(TextScanner words, Command command) =>
        words.Float(out command.X) && words.Float(out command.Y) && words.Float(out command.Z);

    private string? ParseInto(string text, string source, string directory, int depth)
    {
        int lineNumber = 0;
        foreach (string raw in text.Split('\n'))
        {
            ++lineNumber;
            string body = raw.Split('#')[0];
            var words = new TextScanner(body);
            if (!words.Word(out string verb)) continue;
            var command = new Command { Line = lineNumber, Source = source, Text = body.TrimStart(' ', '\t').TrimEnd(' ', '\t', '\r'), Ticks = kDefaultMaxTicks };
            string? why = null;
            string extra;
            switch (verb)
            {
                case "wait" or "hold":
                    command.Kind = verb == "wait" ? Kind.Wait : Kind.Hold;
                    if (!ReadTicks(words, command)) why = "needs a tick count";
                    while (why == null && words.Word(out string key))
                        if (command.Kind == Kind.Wait || !command.Keys.Set(key)) why = "unknown key '" + key + "'";
                    break;
                case "pointer":
                    command.Kind = Kind.Hold;
                    command.Keys.Pointer = true;
                    if (!words.Int(out command.Ticks) || !words.Int(out command.Keys.PointerX) || !words.Int(out command.Keys.PointerY) || command.Ticks <= 0)
                        why = "needs ticks and viewport X Y";
                    else if (words.Word(out string option))
                    {
                        if (option != "down" || words.Word(out _)) why = "expected optional down";
                        command.Keys.PointerDown = true;
                    }
                    break;
                case "type":
                    command.Kind = Kind.Type;
                    if (!words.Word(out command.TypedWord) || words.Word(out _) || !command.TypedWord.All(char.IsAsciiLetterLower)) why = "needs one lowercase word";
                    command.Ticks = command.TypedWord.Length * 2;
                    break;
                case "face":
                    command.Kind = Kind.Face;
                    command.Ticks = 400;
                    if (!words.Float(out command.Yaw)) why = "needs a yaw in degrees";
                    break;
                case "go":
                    command.Kind = Kind.Go;
                    if (!words.Float(out command.X) || !words.Float(out command.Z) || !ReadOptions(words, command, true))
                        why = "needs X Z [jump D] [tol T] [max N] [until COND] [with KEY]...";
                    break;
                case "fly":
                    command.Kind = Kind.Go;
                    command.Fly = true;
                    if (!ReadPlace(words, command) || !ReadOptions(words, command, true))
                        why = "needs X Y Z [jump D] [tol T] [max N] [until COND] [with KEY]...";
                    break;
                case "lift" or "crate":
                    command.Kind = verb == "lift" ? Kind.Lift : Kind.Crate;
                    command.Tolerance = 0.05f;
                    if (!ReadPlace(words, command) || !ReadOptions(words, command, false))
                        why = command.Kind == Kind.Crate ? "needs X Y Z [tol T] [max N]" : "needs X Y Z [max N]";
                    break;
                case "clear" or "near":
                    command.Kind = verb == "clear" ? Kind.Clear : Kind.Near;
                    if (!ReadPlace(words, command) || !words.Float(out command.Radius) || !ReadOptions(words, command, false)) why = "needs X Y Z R [max N]";
                    break;
                case "until" or "expect":
                    command.Kind = verb == "until" ? Kind.Until : Kind.Expect;
                    if (!ReadCondition(words, ref command.Condition) || (command.Kind == Kind.Until && !ReadOptions(words, command, false)))
                        why = "needs FIELD OP VALUE";
                    break;
                case "trace" or "shots":
                    command.Kind = verb == "trace" ? Kind.Trace : Kind.Shots;
                    if (!ReadTicks(words, command)) why = "needs a tick count";
                    break;
                case "wander":
                    command.Kind = Kind.Wander;
                    if (!ReadTicks(words, command)) why = "needs a tick count";
                    while (why == null && words.Word(out string option))
                    {
                        if (option == "seed" && words.UInt(out command.Seed)) continue;
                        if (option == "until" && ReadCondition(words, ref command.Condition)) command.HasCondition = true;
                        else why = "needs N [seed S] [until COND]";
                    }
                    break;
                case "hash": command.Kind = Kind.Hash; break;
                case "say":
                    command.Kind = Kind.Say;
                    command.TypedWord = words.Rest();
                    if (command.TypedWord.Length == 0) why = "needs a text";
                    break;
                case "log": command.Kind = Kind.Log; break;
                case "mortal": command.Kind = Kind.Mortal; break;
                case "end": command.Kind = Kind.End; break;
                case "include":
                    if (!words.Word(out string name))
                    {
                        why = "needs a file";
                        break;
                    }
                    string path = Path.Combine(directory, name);
                    if (depth >= 8) why = "includes nested too deep";
                    else if (!File.Exists(path)) why = "cannot read " + path;
                    else if (ParseInto(File.ReadAllText(path), Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", depth + 1) is { } inside) return inside;
                    else continue;
                    break;
                default: why = "unknown command '" + verb + "'"; break;
            }
            if (why == null && command.Kind is Kind.Face or Kind.Mortal or Kind.End && words.Word(out extra)) why = "unexpected '" + extra + "'";
            if (why != null) return command.Where + ": " + why + ": " + command.Text;
            commands_.Add(command);
        }
        return null;
    }

    private bool Holds(in Condition condition, AutoplayState state)
    {
        float value = condition.Field switch
        {
            Field.X => state.X,
            Field.Y => state.Y,
            Field.Z => state.Z,
            Field.Yaw => state.YawDegrees,
            Field.Tick => state.Tick,
            Field.MissionTick => state.Tick - missionStartTick_,
            Field.Mission => state.Mission,
            Field.Treasures => state.Treasures,
            Field.Eggs => state.Eggs,
            Field.Lives => state.Lives,
            Field.Keys => state.Keys,
            Field.Dynamite => state.Dynamite,
            Field.Vehicle => state.Vehicle,
            Field.Power => state.Power,
            Field.NetPause => state.NetPaused,
            Field.NetPlayers => state.NetPlayers,
            Field.Ground => state.OnGround ? 1.0f : 0.0f,
            Field.Ghost => state.Ghost ? 1.0f : 0.0f,
            Field.Anim => state.Anim,
            Field.Dead => state.Dead ? 1.0f : 0.0f,
            Field.Exit => state.ExitReached ? 1.0f : 0.0f,
            Field.Blitz => state.Blitz,
            Field.Temp => state.Temp,
            Field.Crush => state.Crush,
            Field.Switches => state.SwitchPresses,
            Field.Saws => state.SawsTurning,
            Field.Phase => (int)state.Phase,
            _ => 0.0f,
        };
        return condition.Op switch
        {
            Op.Eq => value == condition.Value,
            Op.Ne => value != condition.Value,
            Op.Lt => value < condition.Value,
            Op.Le => value <= condition.Value,
            Op.Gt => value > condition.Value,
            _ => value >= condition.Value,
        };
    }

    private void Write(AutoplayState state, string text) => log_.Append("t=").Append(Std.ToString(state.Tick)).Append(' ').Append(text).Append('\n');

    private void Fail(AutoplayState state, string text)
    {
        ++failures_;
        Finished = true;
        Write(state, "FAIL " + text);
    }

    private static string F(float value, int decimals = 2) => StdText.Fixed(value, decimals);
    private static string F(Float3 at) => $"{F(at.X)} {F(at.Y)} {F(at.Z)}";

    private void LogChanges(AutoplayState state)
    {
        bool first = !havePrevious_;
        if (first || state.Phase != previous_.Phase) Write(state, "phase " + PhaseName(state.Phase));
        if (first || state.Mission != previous_.Mission) Write(state, "mission " + Std.ToString(state.Mission));
        if (!first && state.Vehicle != previous_.Vehicle) Write(state, "vehicle " + (state.Vehicle is >= 0 and < 6 ? kVehicles[state.Vehicle] : "?"));
        if (!first && (state.Treasures != previous_.Treasures || state.Eggs != previous_.Eggs || state.Lives != previous_.Lives ||
            state.Keys != previous_.Keys || state.Dynamite != previous_.Dynamite))
            Write(state, $"treasures {state.Treasures} eggs {state.Eggs} lives {state.Lives} keys {state.Keys} dynamite {state.Dynamite}");
        if (!first && (state.SwitchPresses != previous_.SwitchPresses || state.SawsTurning != previous_.SawsTurning))
            Write(state, $"switch presses {state.SwitchPresses} saws turning {state.SawsTurning}");
        if (state.Crates.Count != 0 && (first || state.Crates.Count != previous_.Crates.Count))
        {
            Write(state, "crates " + Std.ToString(state.Crates.Count));
            crateRest_ = [.. state.Crates];
        }
        else if (!first)
        {
            for (int i = 0; i < state.Crates.Count && i < crateRest_.Count && i < previous_.Crates.Count; ++i)
            {
                var was = crateRest_[i];
                var now = state.Crates[i];
                var prev = previous_.Crates[i];
                bool moving = prev != now;
                if (traceTicksLeft_ > 0 && moving)
                    Write(state, $"crate moving ({F(prev.X, 4)} {F(prev.Y)} {F(prev.Z, 4)}) -> ({F(now.X, 4)} {F(now.Y)} {F(now.Z, 4)})");
                if (!moving && was != now)
                {
                    Write(state, $"crate ({F(was)}) -> ({F(now)})");
                    crateRest_[i] = now;
                }
            }
        }
        if (first || state.Tick % kPositionEveryTicks == 0 || traceTicksLeft_ > 0)
        {
            Write(state, $"at {F(state.X)} {F(state.Y)} {F(state.Z)} yaw {F(state.YawDegrees, 0)}{(state.OnGround ? "" : " air")}");
            foreach (var at in state.Enemies)
                if (traceTicksLeft_ > 0 && DistanceSquared(at, state) < 9.0f) Write(state, "  enemy at " + F(at));
        }
        traceTicksLeft_ = Std.Max(0, traceTicksLeft_ - 1);
        previous_ = state;
        havePrevious_ = true;
    }

    private static float DistanceSquared(Float3 at, AutoplayState state)
    {
        float dx = at.X - state.X, dy = at.Y - state.Y, dz = at.Z - state.Z;
        return dx * dx + dy * dy + dz * dz;
    }

    private uint NextWander()
    {
        wanderState_ ^= wanderState_ << 13;
        wanderState_ ^= wanderState_ >> 17;
        wanderState_ ^= wanderState_ << 5;
        return wanderState_;
    }

    /// <summary>The keys of this tick. The state is kept: a new one is given every tick.</summary>
    public AutoplayKeys Step(AutoplayState state)
    {
        AutoplayKeys keys = default;
        if (Finished) return keys;
        shotTicksLeft_ = Std.Max(0, shotTicksLeft_ - 1);
        bool justDied = state.Dead && !(havePrevious_ && previous_.Dead);
        if (!havePrevious_ || state.Mission != previous_.Mission) missionStartTick_ = state.Tick;
        LogChanges(state);
        if (justDied)
        {
            foreach (var at in state.Enemies)
                if (DistanceSquared(at, state) < 4.0f) Write(state, "enemy near at " + F(at));
            string line = $"died at {F(state.X)} {F(state.Y)} {F(state.Z)}";
            if (!mortal_)
            {
                Fail(state, line);
                return keys;
            }
            Write(state, line);
        }
        while (current_ < commands_.Count)
        {
            var command = commands_[current_];
            if (commandStartTick_ < 0)
            {
                commandStartTick_ = state.Tick;
                jumped_ = false;
                jumpTicksLeft_ = 0;
                goLastX_ = state.X;
                goLastZ_ = state.Z;
                goStillTicks_ = 0;
                goLastYaw_ = state.YawDegrees;
                goLastY_ = state.Y;
                if (command.Kind is not (Kind.Log or Kind.Expect or Kind.Trace or Kind.Shots)) Write(state, command.Where + ": " + command.Text);
            }
            int elapsed = state.Tick - commandStartTick_;
            bool done = false;
            switch (command.Kind)
            {
                case Kind.Wait or Kind.Hold:
                    done = elapsed >= command.Ticks;
                    if (!done) keys = command.Keys;
                    break;
                case Kind.Type:
                    done = elapsed >= command.Ticks;
                    if (!done && elapsed % 2 == 0) keys.Letter = command.TypedWord[elapsed / 2];
                    break;
                case Kind.Face:
                {
                    float error = WrapDegrees(command.Yaw - state.YawDegrees);
                    done = MathF.Abs(error) <= kFaceToleranceDegrees;
                    keys.Right = !done && error > 0.0f;
                    keys.Left = !done && error < 0.0f;
                    break;
                }
                case Kind.Go: done = Go(command, state, ref keys); break;
                case Kind.Until: done = Holds(command.Condition, state); break;
                case Kind.Wander:
                    done = elapsed >= command.Ticks || (command.HasCondition && Holds(command.Condition, state));
                    if (done) break;
                    if (elapsed == 0)
                    {
                        wanderState_ = unchecked(command.Seed * 2654435761u + 1u);
                        wanderChangeTick_ = 0;
                    }
                    if (elapsed >= wanderChangeTick_)
                    {
                        wanderKeys_ = default;
                        uint walk = NextWander() % 10;
                        wanderKeys_.Up = walk < 6;
                        wanderKeys_.Down = walk == 6;
                        uint turn = NextWander() % 6;
                        wanderKeys_.Left = turn == 0;
                        wanderKeys_.Right = turn == 1;
                        uint more = NextWander() % 20;
                        wanderKeys_.Jump = more < 3;
                        wanderKeys_.Action = more is 3 or 4;
                        wanderKeys_.Fire = more == 5;
                        wanderChangeTick_ = elapsed + 15 + (int)(NextWander() % 45);
                    }
                    keys = wanderKeys_;
                    break;
                case Kind.Clear or Kind.Near:
                {
                    const float kRow = 0.6f;
                    bool any = state.Enemies.Exists(at =>
                    {
                        float dx = at.X - command.X, dy = at.Y - command.Y, dz = at.Z - command.Z;
                        if (command.Lane == 'x') return MathF.Abs(dy) < kRow && MathF.Abs(dz) < kRow && MathF.Abs(dx) < command.Radius;
                        if (command.Lane == 'z') return MathF.Abs(dy) < kRow && MathF.Abs(dx) < kRow && MathF.Abs(dz) < command.Radius;
                        return dx * dx + dy * dy + dz * dz < command.Radius * command.Radius;
                    });
                    done = command.Kind == Kind.Clear ? !any : any;
                    break;
                }
                case Kind.Lift or Kind.Crate:
                    done = (command.Kind == Kind.Lift ? state.Lifts : state.Crates).Exists(at =>
                        MathF.Abs(at.X - command.X) <= command.Tolerance && MathF.Abs(at.Y - command.Y) <= 0.05f &&
                        MathF.Abs(at.Z - command.Z) <= command.Tolerance);
                    break;
                case Kind.Expect:
                    if (Holds(command.Condition, state)) Write(state, "PASS " + command.Text);
                    else
                    {
                        ++failures_;
                        Write(state, "FAIL " + command.Text);
                    }
                    done = true;
                    break;
                case Kind.Log:
                    Write(state, command.Text);
                    done = true;
                    break;
                case Kind.Trace:
                    traceTicksLeft_ = command.Ticks;
                    done = true;
                    break;
                case Kind.Shots:
                    shotTicksLeft_ = command.Ticks;
                    done = true;
                    break;
                case Kind.Hash:
                    hashWanted_ = true;
                    done = true;
                    break;
                case Kind.Say:
                    said_ = command.TypedWord;
                    done = true;
                    break;
                case Kind.Mortal:
                    mortal_ = true;
                    done = true;
                    break;
                case Kind.End:
                    current_ = commands_.Count;
                    continue;
            }
            if (done)
            {
                ++current_;
                commandStartTick_ = -1;
                continue;
            }
            if (command.Kind is not (Kind.Wait or Kind.Hold or Kind.Wander) && elapsed >= command.Ticks)
            {
                Fail(state, $"timeout after {elapsed} ticks: {command.Where}: {command.Text}");
                return default;
            }
            return keys;
        }
        Finished = true;
        Write(state, failures_ == 0 ? "PASS script complete" : $"FAIL script complete with {failures_} failure(s)");
        return default;
    }

    private bool Go(Command command, AutoplayState state, ref AutoplayKeys keys)
    {
        float dx = command.X - state.X;
        float dz = command.Z - state.Z;
        float distance = MathF.Sqrt(dx * dx + dz * dz);
        const float kBodyHalfWidth = 18.0f / 64.0f;
        float flyClimbPerFrame = state.Tick - commandStartTick_ >= 1 ? state.Y - goLastY_ : 0.0f;
        bool still = MathF.Abs(state.X - goLastX_) < 0.001f && MathF.Abs(state.Z - goLastZ_) < 0.001f &&
            MathF.Abs(state.YawDegrees - goLastYaw_) < 0.5f && MathF.Abs(state.Y - goLastY_) < 0.001f;
        goStillTicks_ = still && state.Tick - commandStartTick_ >= 6 ? goStillTicks_ + 1 : 0;
        goLastX_ = state.X;
        goLastZ_ = state.Z;
        goLastYaw_ = state.YawDegrees;
        goLastY_ = state.Y;
        if (command.JumpAt >= 0.0f && !jumped_ &&
            (distance <= command.JumpAt || (goStillTicks_ >= 2 && distance <= command.JumpAt + kBodyHalfWidth + 0.02f)))
        {
            jumped_ = true;
            jumpTicksLeft_ = kJumpTicks;
        }
        bool againstWall = command.Tolerance > 0.0f && goStillTicks_ >= 2 && distance <= command.Tolerance + kBodyHalfWidth + 0.02f;
        bool heightMet = !command.Fly || MathF.Abs(state.Y - command.Y) <= 0.3f;
        if (((distance <= command.Tolerance || againstWall) && jumpTicksLeft_ == 0 && heightMet) ||
            (command.HasCondition && Holds(command.Condition, state))) return true;
        keys = command.Keys;
        const float kDegrees = 57.2957795f;
        float steerRadius = command.Tolerance > 0.0f ? Std.Min(kSteerRadius, command.Tolerance) : kSteerRadius;
        if (distance > steerRadius)
        {
            float error = WrapDegrees(MathF.Atan2(dx, -dz) * kDegrees - state.YawDegrees);
            keys.Up = distance > command.Tolerance && MathF.Abs(error) <= kWalkConeDegrees;
            keys.Right = error > kSteerDeadZoneDegrees;
            keys.Left = error < -kSteerDeadZoneDegrees;
        }
        if (jumpTicksLeft_ > 0)
        {
            keys.Jump = true;
            --jumpTicksLeft_;
        }
        if (command.Fly)
        {
            const float kFlyLookAheadFrames = 12.0f;
            float predicted = state.Y + flyClimbPerFrame * kFlyLookAheadFrames;
            keys.LookUp = keys.LookUp || predicted < command.Y - 0.1f;
            keys.Crouch = keys.Crouch || (!keys.LookUp && predicted > command.Y + 0.25f);
        }
        return false;
    }
}
