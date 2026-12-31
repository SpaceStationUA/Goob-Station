from pathlib import Path
s=Path('Content.Server/_Pirate/ArenaConsole/ADTArenaHordeSystem.Enemies.cs').read_text()
a=s[s.index('    internal struct SeparationPoint'):s.index('    private void UpdateEnemies')]
b=s[s.index('    internal static void CalculateSeparation'):s.index('    private void UpdateContact')]
Path('Tools/native/horde-experiment/Base.cs').write_text('using System.Numerics;\npartial class Trial\n{\n'+a+b+'}\n')
