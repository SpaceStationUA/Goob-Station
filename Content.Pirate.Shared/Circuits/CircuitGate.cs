// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Shared.Factory.Filters;
using Content.Shared.DeviceLinking;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.Circuits;

#region Values

/// <summary>
/// Types of values a circuit gate can work with.
/// </summary>
[Serializable, NetSerializable]
public enum GateValue : byte
{
    Bool,
    Int,
    Number,
    String,
    Any
}

// Pirate: keep network messages and player-supplied YAML strongly typed.
[DataRecord, Serializable, NetSerializable]
public readonly partial record struct CircuitValue(GateValue Kind, float Number = 0, string? Text = null)
{
    public const int MaxText = 128;

    public static readonly CircuitValue Pulse = new(GateValue.Any, 1);
    public static CircuitValue From(bool value) => new(GateValue.Bool, value ? 1 : 0);
    public static CircuitValue From(float value) => new(GateValue.Number, float.IsFinite(value) ? value : 0);
    public static CircuitValue From(string value) => new(GateValue.String, Text: value);

    public bool IsValid() => Kind switch
    {
        GateValue.String => Number == 0 && Text is { Length: <= MaxText },
        GateValue.Number => Text == null && float.IsFinite(Number),
        GateValue.Bool => Text == null && Number is 0 or 1,
        _ => false
    };

    public override string ToString() => Kind switch
    {
        GateValue.String => Text ?? string.Empty,
        GateValue.Number => Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
        GateValue.Any => "pulse",
        _ => Number == 0 ? "false" : "true"
    };
}

#endregion

#region Base CircuitGate

/// <summary>
/// Any kind of gate that can produce an output as part of a circuit in <see cref="CircuitData"/>.
/// </summary>
[ImplicitDataDefinitionForInheritors]
[Serializable, NetSerializable]
public abstract partial class CircuitGate
{
    /// <summary>
    /// Max distance from the center a gate can be placed at.
    /// </summary>
    public static readonly Vector2 MaxOffset = new Vector2(500f, 500f);

    /// <summary>
    /// The circuit input indices of this gate.
    /// </summary>
    [DataField]
    public List<CircuitIndex> Inputs = new();

    // Computed values stay on the server.
    [NonSerialized]
    private CircuitValue _output;

    public virtual CircuitValue Output => _output;

    /// <summary>
    /// Where it is in the editor UI.
    /// </summary>
    [DataField]
    public Vector2 Pos = Vector2.Zero;

    /// <summary>
    /// User-facing name of this gate
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// Category used in the UI to sort gates.
    /// If this is empty, it will not be listed in the picker.
    /// </summary>
    public abstract string Category { get; }

    /// <summary>
    /// User-facing tooltip for this gate, shown on hover.
    /// </summary>
    public abstract string Desc { get; }

    /// <summary>
    /// Type of value this gate can output.
    /// </summary>
    public abstract GateValue OutputType { get; }

    /// <summary>
    /// How many inputs this gate has.
    /// </summary>
    public abstract int InputCount { get; }

    /// <summary>
    /// Update output based on inputs and other gates of a circuit.
    /// </summary>
    public abstract void Update(CircuitComponent comp);

    /// <summary>
    /// Add all variants of this gate to a list of gates.
    /// If there are no variants it just adds itself.
    /// </summary>
    public virtual void AddVariants(List<CircuitGate> gates)
    {
        gates.Add(this);
    }

    protected void SetOutput(bool value) => _output = CircuitValue.From(value);
    protected void SetOutput(float value) => _output = CircuitValue.From(value);
    protected void SetOutput(string value) => _output = CircuitValue.From(value);
    protected void SetOutput(CircuitValue value) => _output = value;

    public bool Validate()
    {
        if (Inputs == null || Inputs.Count > InputCount ||
            !float.IsFinite(Pos.X) || !float.IsFinite(Pos.Y))
            return false;

        switch (this)
        {
            case CircuitConstantGate constant when !constant.Value.IsValid():
            case CircuitLogicGate logic when !Enum.IsDefined(logic.Gate):
            case CircuitStrCompareGate text when !Enum.IsDefined(text.Mode):
            case CircuitMathGate math when !Enum.IsDefined(math.Op):
            case CircuitCompareGate comparison when !Enum.IsDefined(comparison.Op):
            case CircuitTrigGate trig when !Enum.IsDefined(trig.Op):
                return false;
        }

        Pos = ClampPosition(Pos);
        while (Inputs.Count < InputCount)
            Inputs.Add(CircuitIndex.Invalid);
        return true;
    }

    /// <summary>
    /// Clamp a gate position to the allowed range.
    /// </summary>
    public static Vector2 ClampPosition(Vector2 pos)
        => Vector2.Clamp(pos, -MaxOffset, MaxOffset);
}

#endregion

#region Misc

/// <summary>
/// A constant value source.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitConstantGate : CircuitGate
{
    [DataField] public CircuitValue Value;

    public override CircuitValue Output => Value;

    public override string Name => "CONST";
    public override string Category => string.Empty; // UI has a dedicated thing to add constants, hide it
    public override string Desc => Loc.GetString("circuit-desc-const", ("value", Output.ToString()));
    public override GateValue OutputType => GateValue.Any;
    public override int InputCount => 0;

    public override void Update(CircuitComponent comp) {}
}

/// <summary>
/// Stores any value when second input is true.
/// Output is always the stored value.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitMemoryCell : CircuitGate
{
    public override string Name => "MEM";
    public override string Category => Loc.GetString("circuit-category-misc");
    public override GateValue OutputType => GateValue.Any;
    public override string Desc => Loc.GetString("circuit-desc-mem");

    public override int InputCount => 2;

    public override void Update(CircuitComponent comp)
    {
        if (comp.GetBool(Inputs[1]))
            SetOutput(comp.GetValue(Inputs[0]));
    }
}

/// <summary>
/// Choose between second and third inputs based on the first as a bool.
/// The choices can be any type, including different ones.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitIfElse : CircuitGate
{
    public override string Name => "IF";
    public override string Category => Loc.GetString("circuit-category-misc");
    public override GateValue OutputType => GateValue.Any;
    public override string Desc => Loc.GetString("circuit-desc-if");

    public override int InputCount => 3;

    public override void Update(CircuitComponent comp)
    {
        SetOutput(comp.GetBool(Inputs[0])
            ? comp.GetValue(Inputs[1])
            : comp.GetValue(Inputs[2]));
    }
}

#endregion

#region Boolean Logic

/// <summary>
/// A binary logic gate for a circuit.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitLogicGate : CircuitGate
{
    /// <summary>
    /// The binary logic operation to do on the inputs.
    /// </summary>
    [DataField]
    public LogicGate Gate = LogicGate.Or;

    public override string Name => Gate.ToString().ToUpperInvariant();
    public override string Category => Loc.GetString("circuit-category-boolean");
    public override string Desc => Gate switch
    {
        LogicGate.Or => Loc.GetString("circuit-desc-or"),
        LogicGate.And => Loc.GetString("circuit-desc-and"),
        LogicGate.Xor => Loc.GetString("circuit-desc-xor"),
        LogicGate.Nor => Loc.GetString("circuit-desc-nor"),
        LogicGate.Nand => Loc.GetString("circuit-desc-nand"),
        LogicGate.Xnor => Loc.GetString("circuit-desc-xnor"),
        _ => string.Empty
    };
    public override GateValue OutputType => GateValue.Bool;
    public override int InputCount => 2;

    public override void Update(CircuitComponent comp)
    {
        var a = comp.GetBool(Inputs[0]);
        var b = comp.GetBool(Inputs[1]);
        SetOutput(Gate switch
        {
            LogicGate.Or => a || b,
            LogicGate.And => a && b,
            LogicGate.Xor => a != b,
            LogicGate.Nor => !(a || b),
            LogicGate.Nand => !(a && b),
            LogicGate.Xnor => a == b,
            _ => false
        });
    }

    public override void AddVariants(List<CircuitGate> gates)
    {
        var values = (LogicGate[]) Enum.GetValues(typeof(LogicGate));
        foreach (var gate in values)
        {
            gates.Add(new CircuitLogicGate()
            {
                Gate = gate
            });
        }
    }
}

#endregion

#region Strings

/// <summary>
/// Unary gate that gets the length of a string.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitStrLenGate : CircuitGate
{
    public override string Name => "LEN";
    public override string Category => Loc.GetString("circuit-category-strings");
    public override string Desc => Loc.GetString("circuit-desc-len");

    public override GateValue OutputType => GateValue.Int;
    public override int InputCount => 1;

    public override void Update(CircuitComponent comp)
    {
        var s = comp.GetString(Inputs[0]);
        SetOutput(s.Length);
    }
}

/// <summary>
/// Binary gate that gets the integer value of the nth char of a string.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitStrCharGate : CircuitGate
{
    public override string Name => "CHAR";
    public override string Category => Loc.GetString("circuit-category-strings");
    public override string Desc => Loc.GetString("circuit-desc-char");

    public override GateValue OutputType => GateValue.Int;
    public override int InputCount => 2;

    public override void Update(CircuitComponent comp)
    {
        var s = comp.GetString(Inputs[0]);
        var i = comp.GetInt(Inputs[1]);
        SetOutput(i >= 0 && i < s.Length ? (int) s[i] : 0);
    }
}

/// <summary>
/// Unary gate which compares the second input string against the first input string.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitStrCompareGate : CircuitGate
{
    [DataField]
    public NameFilterMode Mode = NameFilterMode.Contain;

    public override string Name => Mode.ToString().ToUpperInvariant();
    public override string Category => Loc.GetString("circuit-category-strings");
    public override string Desc => Mode switch
    {
        NameFilterMode.Contain => Loc.GetString("circuit-desc-contain"),
        NameFilterMode.Start => Loc.GetString("circuit-desc-start"),
        NameFilterMode.End => Loc.GetString("circuit-desc-end"),
        NameFilterMode.Match => Loc.GetString("circuit-desc-match"),
        _ => string.Empty
    };
    public override GateValue OutputType => GateValue.Bool;
    public override int InputCount => 2;

    public override void Update(CircuitComponent comp)
    {
        var s = comp.GetString(Inputs[0]);
        var check = comp.GetString(Inputs[1]);
        SetOutput(Mode switch
        {
            NameFilterMode.Contain => s.Contains(check),
            NameFilterMode.Start => s.StartsWith(check),
            NameFilterMode.End => s.EndsWith(check),
            NameFilterMode.Match => s == check,
            _ => false
        });
    }

    public override void AddVariants(List<CircuitGate> gates)
    {
        var modes = (NameFilterMode[]) Enum.GetValues(typeof(NameFilterMode));
        foreach (var mode in modes)
        {
            gates.Add(new CircuitStrCompareGate()
            {
                Mode = mode
            });
        }
    }
}

/// <summary>
/// Unary gate that makes a string lowercase.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitStrLowerGate : CircuitGate
{
    public override string Name => "LOWER";
    public override string Category => Loc.GetString("circuit-category-strings");
    public override string Desc => Loc.GetString("circuit-desc-lower");

    public override GateValue OutputType => GateValue.String;
    public override int InputCount => 1;

    public override void Update(CircuitComponent comp)
    {
        var s = comp.GetString(Inputs[0]);
        SetOutput(s.ToLowerInvariant());
    }
}

/// <summary>
/// Unary gate that makes a string uppercase.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitStrUpperGate : CircuitGate
{
    public override string Name => "UPPER";
    public override string Category => Loc.GetString("circuit-category-strings");
    public override string Desc => Loc.GetString("circuit-desc-upper");

    public override GateValue OutputType => GateValue.String;
    public override int InputCount => 1;

    public override void Update(CircuitComponent comp)
    {
        var s = comp.GetString(Inputs[0]);
        SetOutput(s.ToUpperInvariant());
    }
}

#endregion

#region Maths

/// <summary>
/// Binary math gate, operating on 2 int or number inputs.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitMathGate : CircuitGate
{
    [DataField]
    public MathOp Op = MathOp.Add;

    public override string Name => Op.ToString().ToUpperInvariant();
    public override string Category => Loc.GetString("circuit-category-math");
    public override string Desc => Op switch
    {
        MathOp.Add => Loc.GetString("circuit-desc-add"),
        MathOp.Sub => Loc.GetString("circuit-desc-sub"),
        MathOp.Mul => Loc.GetString("circuit-desc-mul"),
        MathOp.Div => Loc.GetString("circuit-desc-div"),
        MathOp.Rem => Loc.GetString("circuit-desc-rem"),
        MathOp.Pow => Loc.GetString("circuit-desc-pow"),
        MathOp.Bor => Loc.GetString("circuit-desc-bor"),
        MathOp.Band => Loc.GetString("circuit-desc-band"),
        MathOp.Bxor => Loc.GetString("circuit-desc-bxor"),
        MathOp.Bls => Loc.GetString("circuit-desc-bls"),
        MathOp.Brs => Loc.GetString("circuit-desc-brs"),
        _ => string.Empty
    };
    public override GateValue OutputType => GateValue.Number;
    public override int InputCount => 2;

    public override void Update(CircuitComponent comp)
    {
        var a = comp.GetFloat(Inputs[0]);
        var b = comp.GetFloat(Inputs[1]);
        var ai = (int) Math.Round(a);
        var bi = (int) Math.Round(b);
        SetOutput(Op switch
        {
            // arithmetic
            MathOp.Add => a + b,
            MathOp.Sub => a - b,
            MathOp.Mul => a * b,
            MathOp.Div => b != 0f ? a / b : 0f,
            MathOp.Rem => b != 0f ? a % b : 0f,
            MathOp.Pow => (a != 0f || b >= 0f) ? MathF.Pow(a, b) : 0f,
            // bitwise
            MathOp.Bor => (float) (ai | bi),
            MathOp.Band => (float) (ai & bi),
            MathOp.Bxor => (float) (ai ^ bi),
            MathOp.Bls => (float) (ai << bi),
            MathOp.Brs => (float) (ai >> bi),
            _ => 0f
        });
    }

    public override void AddVariants(List<CircuitGate> gates)
    {
        var ops = (MathOp[]) Enum.GetValues(typeof(MathOp));
        foreach (var op in ops)
        {
            gates.Add(new CircuitMathGate()
            {
                Op = op
            });
        }
    }
}

[Serializable, NetSerializable]
public enum MathOp : byte
{
    Add,
    Sub,
    Mul,
    Div,
    Rem,
    Pow,
    Bor,
    Band,
    Bxor,
    Bls,
    Brs
}

/// <summary>
/// Binary comparison gate, operating on 2 number inputs.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitCompareGate : CircuitGate
{
    [DataField]
    public CompareOp Op = CompareOp.Equal;

    public override string Name => Op switch
    {
        CompareOp.Equal => "==",
        CompareOp.NotEqual => "!=",
        CompareOp.Greater => ">",
        CompareOp.GreaterEqual => ">=",
        CompareOp.Less => "<",
        CompareOp.LessEqual => "<=",
        _ => "?"
    };
    public override string Category => Loc.GetString("circuit-category-comparison");
    public override string Desc => Op switch
    {
        CompareOp.Equal => Loc.GetString("circuit-desc-equal"),
        CompareOp.NotEqual => Loc.GetString("circuit-desc-notequal"),
        CompareOp.Greater => Loc.GetString("circuit-desc-greater"),
        CompareOp.GreaterEqual => Loc.GetString("circuit-desc-greaterequal"),
        CompareOp.Less => Loc.GetString("circuit-desc-less"),
        CompareOp.LessEqual => Loc.GetString("circuit-desc-lessequal"),
        _ => string.Empty
    };
    public override GateValue OutputType => GateValue.Bool;
    public override int InputCount => 2;

    public override void Update(CircuitComponent comp)
    {
        var a = comp.GetFloat(Inputs[0]);
        var b = comp.GetFloat(Inputs[1]);
        SetOutput(Op switch
        {
            CompareOp.Equal => a == b,
            CompareOp.NotEqual => a != b,
            CompareOp.Greater => a > b,
            CompareOp.GreaterEqual => a >= b,
            CompareOp.Less => a < b,
            CompareOp.LessEqual => a <= b,
            _ => false
        });
    }

    public override void AddVariants(List<CircuitGate> gates)
    {
        var ops = (CompareOp[]) Enum.GetValues(typeof(CompareOp));
        foreach (var op in ops)
        {
            gates.Add(new CircuitCompareGate()
            {
                Op = op
            });
        }
    }
}

[Serializable, NetSerializable]
public enum CompareOp : byte
{
    Equal,
    NotEqual,
    Greater,
    GreaterEqual,
    Less,
    LessEqual
}

/// <summary>
/// Unary trigonometry gate, operating on 1 float input.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class CircuitTrigGate : CircuitGate
{
    [DataField]
    public TrigOp Op = TrigOp.Sin;

    public override string Name => Op switch
    {
        TrigOp.Sin => "SIN",
        TrigOp.Cos => "COS",
        TrigOp.Tan => "TAN",
        TrigOp.ASin => "ASIN",
        TrigOp.ACos => "ACOS",
        TrigOp.ATan => "ATAN",
        _ => "?"
    };
    public override string Category => Loc.GetString("circuit-category-trig");
    public override string Desc => Op switch
    {
        TrigOp.Sin => Loc.GetString("circuit-desc-sin"),
        TrigOp.Cos => Loc.GetString("circuit-desc-cos"),
        TrigOp.Tan => Loc.GetString("circuit-desc-tan"),
        TrigOp.ASin => Loc.GetString("circuit-desc-asin"),
        TrigOp.ACos => Loc.GetString("circuit-desc-acos"),
        TrigOp.ATan => Loc.GetString("circuit-desc-atan"),
        _ => string.Empty
    };
    public override GateValue OutputType => GateValue.Number;
    public override int InputCount => 1;

    public override void Update(CircuitComponent comp)
    {
        var n = comp.GetFloat(Inputs[0]);
        SetOutput(Op switch
        {
            TrigOp.Sin => MathF.Sin(n),
            TrigOp.Cos => MathF.Cos(n),
            TrigOp.Tan => MathF.Tan(n),
            TrigOp.ASin => Single.Asin(n),
            TrigOp.ACos => Single.Acos(n),
            TrigOp.ATan => Single.Atan(n),
            _ => 0f
        });
    }

    public override void AddVariants(List<CircuitGate> gates)
    {
        var ops = (TrigOp[]) Enum.GetValues(typeof(TrigOp));
        foreach (var op in ops)
        {
            gates.Add(new CircuitTrigGate()
            {
                Op = op
            });
        }
    }
}

[Serializable, NetSerializable]
public enum TrigOp : byte
{
    Sin,
    Cos,
    Tan,
    ASin,
    ACos,
    ATan
}

#endregion
