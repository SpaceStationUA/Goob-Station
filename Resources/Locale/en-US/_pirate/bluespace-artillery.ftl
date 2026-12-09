ent-BluespaceArtilleryGenerator = Novaliss Cannon generator
    .desc = The rear section of the Novaliss Cannon. Link it to the fusor with a multitool.
ent-BluespaceArtilleryFusor = Novaliss Cannon fusor
    .desc = The middle section of the Novaliss Cannon. It draws the power for every shot.
ent-BluespaceArtilleryBore = Novaliss Cannon bore
    .desc = The front section of the Novaliss Cannon. Never stand in front of it.
ent-BluespaceArtilleryCannon = Novaliss Cannon
    .desc = A huge cannon, the Novaliss Cannon. Stay away from the muzzle.
ent-ComputerBluespaceArtillery = Novaliss Cannon control computer
    .desc = Aims, charges and fires the Novaliss Cannon.
ent-BluespaceArtilleryGeneratorMachineCircuitboard = Novaliss Cannon generator machine board
ent-BluespaceArtilleryFusorMachineCircuitboard = Novaliss Cannon fusor machine board
ent-BluespaceArtilleryBoreMachineCircuitboard = Novaliss Cannon bore machine board
ent-BluespaceArtilleryConsoleCircuitboard = Novaliss Cannon control computer board
ent-CrateEngineeringBluespaceArtillery = Novaliss Cannon circuit boards crate
    .desc = Circuit boards for the Novaliss Cannon and its control computer.
ent-BluespaceArtilleryLocator = Novaliss Cannon target locator
    .desc = Emits a signal the Novaliss Cannon console can lock onto.

ent-BluespaceArtilleryCannonWest = Novaliss Cannon
    .desc = A huge cannon, the Novaliss Cannon. Stay away from the muzzle.
ent-BluespaceArtillerySplashEast = Novaliss Cannon muzzle flash
ent-BluespaceArtillerySplashWest = Novaliss Cannon muzzle flash
ent-BluespaceArtilleryBeam = Novaliss Cannon beam
ent-BluespaceArtilleryImpact = Novaliss Cannon impact

bsa-ui-title = Novaliss Cannon Control
bsa-ui-status = Status: { $status }
bsa-status-unassembled = not assembled
bsa-status-idle = ready to fire
bsa-status-charging = charging ({ $percent }%)
bsa-status-cooldown = recharging ({ $seconds } s)
bsa-ui-cannon = Fusor tile: X={ $x }, Y={ $y }. Cannon faces { $dir }.
bsa-ui-assemble = Finalize assembly
bsa-ui-gps-header = Fire at GPS / beacon signal
bsa-ui-gps-empty = No active signals. Switch Visibility on in a GPS to list it here.
bsa-ui-fire = Fire
bsa-ui-fire-confirm = Confirm!
bsa-dir-north = north
bsa-dir-south = south
bsa-dir-east = east
bsa-dir-west = west
bsa-dir-unknown = unknown

bsa-link-buffered = Fusor saved to the multitool buffer.
bsa-link-done = Linked to the fusor.
bsa-link-no-buffer = Use the multitool on the fusor first.

bsa-assembled = The Novaliss Cannon hums to life.
bsa-disassembled = The Novaliss Cannon falls apart!
bsa-fizzle-no-power = The fusor lost power and the charge dissipates!

bsa-error-disabled = The Novaliss Cannon has been disabled.
bsa-error-access-denied = Access denied.
bsa-error-not-ready = The artillery is not ready to fire.
bsa-error-no-grid = The console must be built on a station.
bsa-error-missing-part = Generator, fusor and bore must all be within range of the console.
bsa-error-duplicate-part = More than one machine of the same type is in range.
bsa-error-not-linked = The generator and bore must both be linked to the fusor with a multitool.
bsa-error-alignment = Generator, fusor and bore must stand on three adjacent tiles in a horizontal (east-west) line, fusor in the middle.
bsa-error-blocked = The cannon needs an 11x3 area clear of walls, machines and people. The console must stand outside it.
bsa-error-no-floor = The whole 11x3 area of the cannon must have a floor.
bsa-error-no-power = The fusor is not powered. Check the room's APC.
bsa-error-bad-target = That signal is gone.

bsa-announce-sender = Novaliss Cannon
bsa-announce-charge = The Novaliss Cannon is charging! Stay clear of the cannon's firing line.
bsa-announce-fire = The Novaliss Cannon fired at: { $target }

bsa-ui-mode-header = Fire mode
bsa-ui-mode-standard = Standard
bsa-ui-mode-sniper = Sniper
bsa-ui-mode-standard-desc = Large blast with a wide radius.
bsa-ui-mode-sniper-desc = Extremely powerful blast with a very steep falloff: only a few tiles around the target.
