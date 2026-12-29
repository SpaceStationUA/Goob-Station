// SPDX-License-Identifier: MIT
// Arrow controls and feedback from the OmuStation arm wrestling port (Natch and fish).

using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Player;

namespace Content.Shared._Pirate.Input;

public static class ArrowSequence
{
    private static readonly Direction[] Arrows = [Direction.North, Direction.South, Direction.West, Direction.East];
    private static readonly int[] MajorScale = [0, 2, 4, 5, 7, 9, 11, 12];

    public static void Bind<T>(Action<EntityUid, Direction, IFullInputCmdMessage> press)
    {
        CommandBinds.Builder
            .Bind(EngineKeyFunctions.MoveUp, new ArrowInput(press, Direction.North))
            .Bind(EngineKeyFunctions.MoveDown, new ArrowInput(press, Direction.South))
            .Bind(EngineKeyFunctions.MoveLeft, new ArrowInput(press, Direction.West))
            .Bind(EngineKeyFunctions.MoveRight, new ArrowInput(press, Direction.East))
            .Register<T>();
    }

    public static Direction[] Generate(int seed, int length, int skip = 0)
    {
        var random = new System.Random(seed);
        for (var i = 0; i < skip; i++)
        {
            random.Next(Arrows.Length);
        }

        var sequence = new Direction[length];
        for (var index = 0; index < sequence.Length; index++)
        {
            sequence[index] = Arrows[random.Next(Arrows.Length)];
        }

        return sequence;
    }

    public static float KeyPitch(int progress, int length)
    {
        var top = MajorScale.Length - 1;
        var step = MajorScale[(int) MathF.Round(progress * top / (float) Math.Max(1, length - 1))];
        return MathF.Pow(2f, step / 12f);
    }

    private sealed class ArrowInput(Action<EntityUid, Direction, IFullInputCmdMessage> press, Direction direction) : InputCmdHandler
    {
        public override bool HandleCmdMessage(IEntityManager entManager, ICommonSession? session, IFullInputCmdMessage message)
        {
            if (message.State == BoundKeyState.Down && session?.AttachedEntity is { } user)
                press(user, direction, message);

            return false;
        }
    }
}
