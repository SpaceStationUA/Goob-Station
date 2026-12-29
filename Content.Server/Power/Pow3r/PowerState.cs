// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Robust.Shared.Utility;

namespace Content.Server.Power.Pow3r
{
    public sealed class PowerState
    {
        public static readonly JsonSerializerOptions SerializerOptions = new()
        {
            IncludeFields = true,
            Converters = {new NodeIdJsonConverter()}
        };

        public GenIdStorage<Supply> Supplies = new();
        public GenIdStorage<Network> Networks = new();
        public GenIdStorage<Load> Loads = new();
        public GenIdStorage<Battery> Batteries = new();
        public List<List<Network>>? GroupedNets;
        internal readonly PowerSoA SoA = new();

        public readonly struct NodeId : IEquatable<NodeId>
        {
            public readonly int Index;
            public readonly int Generation;

            public long Combined => (uint) Index | ((long) Generation << 32);

            public NodeId(int index, int generation)
            {
                Index = index;
                Generation = generation;
            }

            public NodeId(long combined)
            {
                Index = (int) combined;
                Generation = (int) (combined >> 32);
            }

            public bool Equals(NodeId other)
            {
                return Index == other.Index && Generation == other.Generation;
            }

            public override bool Equals(object? obj)
            {
                return obj is NodeId other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(Index, Generation);
            }

            public static bool operator ==(NodeId left, NodeId right)
            {
                return left.Equals(right);
            }

            public static bool operator !=(NodeId left, NodeId right)
            {
                return !left.Equals(right);
            }

            public override string ToString()
            {
                return $"{Index} (G{Generation})";
            }
        }

        public static class GenIdStorage
        {
            public static GenIdStorage<T> FromEnumerable<T>(IEnumerable<(NodeId, T)> enumerable)
            {
                return GenIdStorage<T>.FromEnumerable(enumerable);
            }
        }

        public sealed class GenIdStorage<T>
        {
            // This is an implementation of "generational index" storage.
            //
            // The advantage of this storage method is extremely fast, O(1) lookup (way faster than Dictionary).
            // Resolving a value in the storage is a single array load and generation compare. Extremely fast.
            // Indices can also be cached into temporary
            // Disadvantages are that storage cannot be shrunk, and sparse storage is inefficient space wise.
            // Also this implementation does not have optimizations necessary to make sparse iteration efficient.
            //
            // The idea here is that the index type (NodeId in this case) has both an index and a generation.
            // The index is an integer index into the storage array, the generation is used to avoid use-after-free.
            //
            // Empty slots in the array form a linked list of free slots.
            // When we allocate a new slot, we pop one link off this linked list and hand out its index + generation.
            //
            // When we free a node, we bump the generation of the slot and make it the head of the linked list.
            // The generation being bumped means that any IDs to this slot will fail to resolve (generation mismatch).
            //

            // Index of the next free slot to use when allocating a new one.
            // If this is int.MaxValue,
            // it basically means "no slot available" and the next allocation call should resize the array storage.
            private int _nextFree = int.MaxValue;
            private Slot[] _storage;

            public int Count { get; private set; }

            public ref T this[NodeId id]
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get
                {
                    ref var slot = ref _storage[id.Index];
                    if (slot.Generation != id.Generation)
                        ThrowKeyNotFound();

                    return ref slot.Value;
                }
            }

            public GenIdStorage()
            {
                _storage = Array.Empty<Slot>();
            }

            public static GenIdStorage<T> FromEnumerable(IEnumerable<(NodeId, T)> enumerable)
            {
                var storage = new GenIdStorage<T>();

                // Cache enumerable to array to do double enumeration.
                var cache = enumerable.ToArray();

                if (cache.Length == 0)
                    return storage;

                // Figure out max size necessary and set storage size to that.
                var maxSize = cache.Max(tup => tup.Item1.Index) + 1;
                storage._storage = new Slot[maxSize];

                // Fill in slots.
                foreach (var (id, value) in cache)
                {
                    DebugTools.Assert(id.Generation != 0, "Generation cannot be 0");

                    ref var slot = ref storage._storage[id.Index];
                    DebugTools.Assert(slot.Generation == 0, "Duplicate key index!");

                    slot.Generation = id.Generation;
                    slot.Value = value;
                    slot.NextSlot = -1;
                }

                // Go through empty slots and build the free chain.
                var nextFree = int.MaxValue;
                for (var i = 0; i < storage._storage.Length; i++)
                {
                    ref var slot = ref storage._storage[i];

                    if (slot.NextSlot == -1)
                        // Slot in use.
                        continue;

                    slot.NextSlot = nextFree;
                    nextFree = i;
                }

                storage.Count = cache.Length;
                storage._nextFree = nextFree;

                // Sanity check for a former bug with save/load.
                DebugTools.Assert(storage.Values.Count() == storage.Count);

                return storage;
            }

            public ref T Allocate(out NodeId id)
            {
                if (_nextFree == int.MaxValue)
                    ReAllocate();

                var idx = _nextFree;
                ref var slot = ref _storage[idx];

                Count += 1;
                _nextFree = slot.NextSlot;
                // NextSlot = -1 indicates filled.
                slot.NextSlot = -1;

                id = new NodeId(idx, slot.Generation);
                return ref slot.Value;
            }

            public void Free(NodeId id)
            {
                var idx = id.Index;
                ref var slot = ref _storage[idx];
                if (slot.Generation != id.Generation)
                    ThrowKeyNotFound();

                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                    slot.Value = default!;

                Count -= 1;
                slot.Generation += 1;
                slot.NextSlot = _nextFree;
                _nextFree = idx;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private void ReAllocate()
            {
                var oldLength = _storage.Length;
                var newLength = Math.Max(oldLength, 2) * 2;

                ReAllocateTo(newLength);
            }

            private void ReAllocateTo(int newSize)
            {
                var oldLength = _storage.Length;
                DebugTools.Assert(newSize >= oldLength, "Cannot shrink GenIdStorage");

                Array.Resize(ref _storage, newSize);

                for (var i = oldLength; i < newSize - 1; i++)
                {
                    // Build linked list chain for newly allocated segment.
                    ref var slot = ref _storage[i];
                    slot.NextSlot = i + 1;
                    // Every slot starts at generation 1.
                    slot.Generation = 1;
                }

                _storage[^1].NextSlot = _nextFree;

                _nextFree = oldLength;
            }

            public ValuesCollection Values => new(this);

            private struct Slot
            {
                // Next link on the free list. if int.MaxValue then this is the tail.
                // If negative, this slot is occupied.
                public int NextSlot;
                // Generation of this slot.
                public int Generation;
                public T Value;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static void ThrowKeyNotFound()
            {
                throw new KeyNotFoundException();
            }

            public readonly struct ValuesCollection : IReadOnlyCollection<T>
            {
                private readonly GenIdStorage<T> _owner;

                public ValuesCollection(GenIdStorage<T> owner)
                {
                    _owner = owner;
                }

                public Enumerator GetEnumerator()
                {
                    return new Enumerator(_owner);
                }

                public int Count => _owner.Count;

                IEnumerator IEnumerable.GetEnumerator()
                {
                    return GetEnumerator();
                }

                IEnumerator<T> IEnumerable<T>.GetEnumerator()
                {
                    return GetEnumerator();
                }

                public struct Enumerator : IEnumerator<T>
                {
                    // Save the array in the enumerator here to avoid a few pointer dereferences.
                    private readonly Slot[] _owner;
                    private int _index;

                    public Enumerator(GenIdStorage<T> owner)
                    {
                        _owner = owner._storage;
                        Current = default!;
                        _index = -1;
                    }

                    public bool MoveNext()
                    {
                        while (true)
                        {
                            _index += 1;
                            if (_index >= _owner.Length)
                                return false;

                            ref var slot = ref _owner[_index];

                            if (slot.NextSlot < 0)
                            {
                                Current = slot.Value;
                                return true;
                            }
                        }
                    }

                    public void Reset()
                    {
                        _index = -1;
                    }

                    object IEnumerator.Current => Current!;

                    public T Current { get; private set; }

                    public void Dispose()
                    {
                    }
                }
            }
        }

        public sealed class NodeIdJsonConverter : JsonConverter<NodeId>
        {
            public override NodeId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                return new NodeId(reader.GetInt64());
            }

            public override void Write(Utf8JsonWriter writer, NodeId value, JsonSerializerOptions options)
            {
                writer.WriteNumberValue(value.Combined);
            }
        }

        public sealed class Supply
        {
            private PowerSoA? _soa;
            private int _slot;

            private bool _enabled = true;
            private bool _paused;
            private float _maxSupply;
            private float _supplyRampRate = 5000;
            private float _supplyRampTolerance = 5000;
            private float _supplyRampScaling = 1.2f;
            private float _currentSupply;
            private float _supplyRampTarget;
            private float _supplyRampPosition;
            private float _availableSupply;

            [ViewVariables] public NodeId Id;

            // == Static parameters ==
            [ViewVariables(VVAccess.ReadWrite)]
            public bool Enabled
            {
                get => _soa != null ? (_soa.Supplies[_slot].Flags & PowerSoAFlags.SupplyEnabled) != 0 : _enabled;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.Supplies[_slot].Flags;
                        if (value) f |= PowerSoAFlags.SupplyEnabled;
                        else f &= unchecked((byte)~PowerSoAFlags.SupplyEnabled);
                    }
                    else
                    {
                        _enabled = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public bool Paused
            {
                get => _soa != null ? (_soa.Supplies[_slot].Flags & PowerSoAFlags.SupplyPaused) != 0 : _paused;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.Supplies[_slot].Flags;
                        if (value) f |= PowerSoAFlags.SupplyPaused;
                        else f &= unchecked((byte)~PowerSoAFlags.SupplyPaused);
                    }
                    else
                    {
                        _paused = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float MaxSupply
            {
                get => _soa != null ? _soa.Supplies[_slot].MaxSupply : _maxSupply;
                set { if (_soa != null) _soa.Supplies[_slot].MaxSupply = value; else _maxSupply = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float SupplyRampRate
            {
                get => _soa != null ? _soa.Supplies[_slot].RampRate : _supplyRampRate;
                set { if (_soa != null) _soa.Supplies[_slot].RampRate = value; else _supplyRampRate = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float SupplyRampTolerance
            {
                get => _soa != null ? _soa.Supplies[_slot].RampTolerance : _supplyRampTolerance;
                set { if (_soa != null) _soa.Supplies[_slot].RampTolerance = value; else _supplyRampTolerance = value; }
            }

            // Goobstation
            [ViewVariables]
            public float SupplyRampScaling // if you want to set this below 1, you're very likely doing something wrong
            {
                get => _soa != null ? _soa.Supplies[_slot].RampScaling : _supplyRampScaling;
                set { if (_soa != null) _soa.Supplies[_slot].RampScaling = value; else _supplyRampScaling = value; }
            }

            // == Runtime parameters ==

            /// <summary>
            ///     Actual power supplied last network update.
            /// </summary>
            [ViewVariables(VVAccess.ReadWrite)]
            public float CurrentSupply
            {
                get => _soa != null ? _soa.Supplies[_slot].CurrentSupply : _currentSupply;
                set { if (_soa != null) _soa.Supplies[_slot].CurrentSupply = value; else _currentSupply = value; }
            }

            /// <summary>
            ///     The amount of power we WANT to be supplying to match grid load.
            /// </summary>
            [ViewVariables(VVAccess.ReadWrite)] [JsonIgnore]
            public float SupplyRampTarget
            {
                get => _soa != null ? _soa.Supplies[_slot].RampTarget : _supplyRampTarget;
                set { if (_soa != null) _soa.Supplies[_slot].RampTarget = value; else _supplyRampTarget = value; }
            }

            /// <summary>
            ///     Position of the supply ramp.
            /// </summary>
            [ViewVariables(VVAccess.ReadWrite)]
            public float SupplyRampPosition
            {
                get => _soa != null ? _soa.Supplies[_slot].RampPosition : _supplyRampPosition;
                set { if (_soa != null) _soa.Supplies[_slot].RampPosition = value; else _supplyRampPosition = value; }
            }

            [ViewVariables] [JsonIgnore] public NodeId LinkedNetwork;

            /// <summary>
            ///     Supply available during a tick. The actual current supply will be less than or equal to this. Used
            ///     during calculations.
            /// </summary>
            [JsonIgnore]
            public float AvailableSupply
            {
                get => _soa != null ? _soa.Supplies[_slot].AvailableSupply : _availableSupply;
                set { if (_soa != null) _soa.Supplies[_slot].AvailableSupply = value; else _availableSupply = value; }
            }

            internal void Bind(PowerSoA soa, int slot)
            {
                soa.EnsureSupplyCapacity(slot + 1);
                var flags = PowerSoAFlags.SupplyAlive;
                if (_enabled) flags |= PowerSoAFlags.SupplyEnabled;
                if (_paused) flags |= PowerSoAFlags.SupplyPaused;
                soa.Supplies[slot] = new RawSupply
                {
                    MaxSupply = _maxSupply,
                    RampRate = _supplyRampRate,
                    RampTolerance = _supplyRampTolerance,
                    RampScaling = _supplyRampScaling,
                    CurrentSupply = _currentSupply,
                    RampTarget = _supplyRampTarget,
                    RampPosition = _supplyRampPosition,
                    AvailableSupply = _availableSupply,
                    Flags = flags,
                };
                _soa = soa;
                _slot = slot;
                soa.AliveSuppliesDirty = true;
            }

            internal void Unbind()
            {
                if (_soa == null)
                    return;

                ref var s = ref _soa.Supplies[_slot];
                _enabled = (s.Flags & PowerSoAFlags.SupplyEnabled) != 0;
                _paused = (s.Flags & PowerSoAFlags.SupplyPaused) != 0;
                _maxSupply = s.MaxSupply;
                _supplyRampRate = s.RampRate;
                _supplyRampTolerance = s.RampTolerance;
                _supplyRampScaling = s.RampScaling;
                _currentSupply = s.CurrentSupply;
                _supplyRampTarget = s.RampTarget;
                _supplyRampPosition = s.RampPosition;
                _availableSupply = s.AvailableSupply;
                s.Flags = 0;
                _soa.AliveSuppliesDirty = true;
                _soa = null;
            }
        }

        public sealed class Load
        {
            private PowerSoA? _soa;
            private int _slot;

            private bool _enabled = true;
            private bool _paused;
            private float _desiredPower;
            private float _receivingPower;

            [ViewVariables] public NodeId Id;

            // == Static parameters ==
            [ViewVariables(VVAccess.ReadWrite)]
            public bool Enabled
            {
                get => _soa != null ? (_soa.LoadFlags[_slot] & PowerSoAFlags.LoadEnabled) != 0 : _enabled;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.LoadFlags[_slot];
                        var prev = (f & PowerSoAFlags.LoadEnabled) != 0;
                        if (prev == value)
                            return;
                        if (value) f |= PowerSoAFlags.LoadEnabled;
                        else f &= unchecked((byte)~PowerSoAFlags.LoadEnabled);
                        _soa.MarkLoadDirty(_slot);
                    }
                    else
                    {
                        _enabled = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public bool Paused
            {
                get => _soa != null ? (_soa.LoadFlags[_slot] & PowerSoAFlags.LoadPaused) != 0 : _paused;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.LoadFlags[_slot];
                        var prev = (f & PowerSoAFlags.LoadPaused) != 0;
                        if (prev == value)
                            return;
                        if (value) f |= PowerSoAFlags.LoadPaused;
                        else f &= unchecked((byte)~PowerSoAFlags.LoadPaused);
                        _soa.MarkLoadDirty(_slot);
                    }
                    else
                    {
                        _paused = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float DesiredPower
            {
                get => _soa != null ? _soa.LoadDesired[_slot] : _desiredPower;
                set
                {
                    if (_soa != null)
                    {
                        if (_soa.LoadDesired[_slot] == value)
                            return;
                        _soa.LoadDesired[_slot] = value;
                        _soa.MarkLoadDirty(_slot);
                    }
                    else
                    {
                        _desiredPower = value;
                    }
                }
            }

            // == Runtime parameters ==
            [ViewVariables(VVAccess.ReadWrite)]
            public float ReceivingPower
            {
                get => _soa != null ? _soa.LoadReceiving[_slot] : _receivingPower;
                set { if (_soa != null) _soa.LoadReceiving[_slot] = value; else _receivingPower = value; }
            }

            [ViewVariables] [JsonIgnore] public NodeId LinkedNetwork;

            internal void MarkDirty()
            {
                _soa?.MarkLoadDirty(_slot);
            }

            internal void Bind(PowerSoA soa, int slot)
            {
                soa.EnsureLoadCapacity(slot + 1);
                var flags = PowerSoAFlags.LoadAlive;
                if (_enabled) flags |= PowerSoAFlags.LoadEnabled;
                if (_paused) flags |= PowerSoAFlags.LoadPaused;
                soa.LoadDesired[slot] = _desiredPower;
                soa.LoadReceiving[slot] = _receivingPower;
                soa.LoadPrevRecv[slot] = _receivingPower;
                soa.LoadFlags[slot] = flags;
                _soa = soa;
                _slot = slot;
                soa.AliveLoadsDirty = true;
                soa.MarkLoadDirty(slot);
            }

            internal void Unbind()
            {
                if (_soa == null)
                    return;

                var flags = _soa.LoadFlags[_slot];
                _enabled = (flags & PowerSoAFlags.LoadEnabled) != 0;
                _paused = (flags & PowerSoAFlags.LoadPaused) != 0;
                _desiredPower = _soa.LoadDesired[_slot];
                _receivingPower = _soa.LoadReceiving[_slot];
                _soa.LoadFlags[_slot] = 0;
                _soa.AliveLoadsDirty = true;
                _soa = null;
            }
        }

        public sealed class Battery
        {
            private PowerSoA? _soa;
            private int _slot;

            private bool _enabled = true;
            private bool _paused;
            private bool _canDischarge = true;
            private bool _canCharge = true;
            private float _capacity;
            private float _maxChargeRate;
            private float _maxSupply;
            private float _supplyRampTolerance = 5000;
            private float _supplyRampRate = 5000;
            private float _efficiency = 1;
            private float _supplyRampPosition;
            private float _currentSupply;
            private float _currentStorage;
            private float _currentReceiving;
            private float _loadingNetworkDemand;
            private bool _supplyingMarked;
            private bool _loadingMarked;
            private float _availableSupply;
            private float _desiredPower;
            private float _supplyRampTarget;
            private float _maxEffectiveSupply;

            [ViewVariables] public NodeId Id;

            // == Static parameters ==
            [ViewVariables(VVAccess.ReadWrite)]
            public bool Enabled
            {
                get => _soa != null ? (_soa.Batteries[_slot].Flags & PowerSoAFlags.BatEnabled) != 0 : _enabled;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.Batteries[_slot].Flags;
                        if (value) f |= PowerSoAFlags.BatEnabled;
                        else f &= unchecked((byte)~PowerSoAFlags.BatEnabled);
                    }
                    else
                    {
                        _enabled = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public bool Paused
            {
                get => _soa != null ? (_soa.Batteries[_slot].Flags & PowerSoAFlags.BatPaused) != 0 : _paused;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.Batteries[_slot].Flags;
                        var prev = (f & PowerSoAFlags.BatPaused) != 0;
                        if (prev == value)
                            return;
                        if (value) f |= PowerSoAFlags.BatPaused;
                        else f &= unchecked((byte)~PowerSoAFlags.BatPaused);
                        _soa.MarkBatSupplyDirty(_slot);
                    }
                    else
                    {
                        _paused = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public bool CanDischarge
            {
                get => _soa != null ? (_soa.Batteries[_slot].Flags & PowerSoAFlags.BatCanDischarge) != 0 : _canDischarge;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.Batteries[_slot].Flags;
                        if (value) f |= PowerSoAFlags.BatCanDischarge;
                        else f &= unchecked((byte)~PowerSoAFlags.BatCanDischarge);
                    }
                    else
                    {
                        _canDischarge = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public bool CanCharge
            {
                get => _soa != null ? (_soa.Batteries[_slot].Flags & PowerSoAFlags.BatCanCharge) != 0 : _canCharge;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.Batteries[_slot].Flags;
                        if (value) f |= PowerSoAFlags.BatCanCharge;
                        else f &= unchecked((byte)~PowerSoAFlags.BatCanCharge);
                    }
                    else
                    {
                        _canCharge = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float Capacity
            {
                get => _soa != null ? _soa.Batteries[_slot].Capacity : _capacity;
                set { if (_soa != null) _soa.Batteries[_slot].Capacity = value; else _capacity = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float MaxChargeRate
            {
                get => _soa != null ? _soa.Batteries[_slot].MaxChargeRate : _maxChargeRate;
                set { if (_soa != null) _soa.Batteries[_slot].MaxChargeRate = value; else _maxChargeRate = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)] public float MaxThroughput; // 0 = infinite cuz imgui

            [ViewVariables(VVAccess.ReadWrite)]
            public float MaxSupply
            {
                get => _soa != null ? _soa.Batteries[_slot].MaxSupply : _maxSupply;
                set { if (_soa != null) _soa.Batteries[_slot].MaxSupply = value; else _maxSupply = value; }
            }

            /// <summary>
            ///     The batteries supply ramp tolerance. This is an always available supply added to the ramped supply.
            /// </summary>
            /// <remarks>
            ///     Note that this MUST BE GREATER THAN ZERO, otherwise the current battery ramping calculation will not work.
            /// </remarks>
            [ViewVariables(VVAccess.ReadWrite)]
            public float SupplyRampTolerance
            {
                get => _soa != null ? _soa.Batteries[_slot].RampTolerance : _supplyRampTolerance;
                set { if (_soa != null) _soa.Batteries[_slot].RampTolerance = value; else _supplyRampTolerance = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float SupplyRampRate
            {
                get => _soa != null ? _soa.Batteries[_slot].RampRate : _supplyRampRate;
                set { if (_soa != null) _soa.Batteries[_slot].RampRate = value; else _supplyRampRate = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float Efficiency
            {
                get => _soa != null ? _soa.Batteries[_slot].Efficiency : _efficiency;
                set { if (_soa != null) _soa.Batteries[_slot].Efficiency = value; else _efficiency = value; }
            }

            // == Runtime parameters ==
            [ViewVariables(VVAccess.ReadWrite)]
            public float SupplyRampPosition
            {
                get => _soa != null ? _soa.Batteries[_slot].RampPosition : _supplyRampPosition;
                set { if (_soa != null) _soa.Batteries[_slot].RampPosition = value; else _supplyRampPosition = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float CurrentSupply
            {
                get => _soa != null ? _soa.Batteries[_slot].CurrentSupply : _currentSupply;
                set
                {
                    if (_soa != null)
                    {
                        if (_soa.Batteries[_slot].CurrentSupply == value)
                            return;
                        _soa.Batteries[_slot].CurrentSupply = value;
                        _soa.MarkBatSupplyDirty(_slot);
                    }
                    else
                    {
                        _currentSupply = value;
                    }
                }
            }

            // Pirate: baseline workers own disjoint batteries and publish via a full scan.
            // Never append to the shared dirty list from those workers.
            internal void SetSolvedSupply(float value)
            {
                if (_soa != null)
                    _soa.Batteries[_slot].CurrentSupply = value;
                else
                    _currentSupply = value;
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float CurrentStorage
            {
                get => _soa != null ? _soa.Batteries[_slot].CurrentStorage : _currentStorage;
                set { if (_soa != null) _soa.Batteries[_slot].CurrentStorage = value; else _currentStorage = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float CurrentReceiving
            {
                get => _soa != null ? _soa.Batteries[_slot].CurrentReceiving : _currentReceiving;
                set { if (_soa != null) _soa.Batteries[_slot].CurrentReceiving = value; else _currentReceiving = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)]
            public float LoadingNetworkDemand
            {
                get => _soa != null ? _soa.Batteries[_slot].LoadingNetworkDemand : _loadingNetworkDemand;
                set { if (_soa != null) _soa.Batteries[_slot].LoadingNetworkDemand = value; else _loadingNetworkDemand = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)] [JsonIgnore]
            public bool SupplyingMarked
            {
                get => _soa != null ? (_soa.Batteries[_slot].Flags & PowerSoAFlags.BatSupMarked) != 0 : _supplyingMarked;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.Batteries[_slot].Flags;
                        if (value) f |= PowerSoAFlags.BatSupMarked;
                        else f &= unchecked((byte)~PowerSoAFlags.BatSupMarked);
                    }
                    else
                    {
                        _supplyingMarked = value;
                    }
                }
            }

            [ViewVariables(VVAccess.ReadWrite)] [JsonIgnore]
            public bool LoadingMarked
            {
                get => _soa != null ? (_soa.Batteries[_slot].Flags & PowerSoAFlags.BatLoadMarked) != 0 : _loadingMarked;
                set
                {
                    if (_soa != null)
                    {
                        ref var f = ref _soa.Batteries[_slot].Flags;
                        if (value) f |= PowerSoAFlags.BatLoadMarked;
                        else f &= unchecked((byte)~PowerSoAFlags.BatLoadMarked);
                    }
                    else
                    {
                        _loadingMarked = value;
                    }
                }
            }

            /// <summary>
            ///     Amount of supply that the battery can provide this tick.
            /// </summary>
            [ViewVariables(VVAccess.ReadWrite)] [JsonIgnore]
            public float AvailableSupply
            {
                get => _soa != null ? _soa.Batteries[_slot].AvailableSupply : _availableSupply;
                set { if (_soa != null) _soa.Batteries[_slot].AvailableSupply = value; else _availableSupply = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)] [JsonIgnore]
            public float DesiredPower
            {
                get => _soa != null ? _soa.Batteries[_slot].DesiredPower : _desiredPower;
                set { if (_soa != null) _soa.Batteries[_slot].DesiredPower = value; else _desiredPower = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)] [JsonIgnore]
            public float SupplyRampTarget
            {
                get => _soa != null ? _soa.Batteries[_slot].RampTarget : _supplyRampTarget;
                set { if (_soa != null) _soa.Batteries[_slot].RampTarget = value; else _supplyRampTarget = value; }
            }

            [ViewVariables(VVAccess.ReadWrite)] [JsonIgnore]
            public NodeId LinkedNetworkCharging;

            [ViewVariables(VVAccess.ReadWrite)] [JsonIgnore]
            public NodeId LinkedNetworkDischarging;

            /// <summary>
            ///  Theoretical maximum effective supply, assuming the network providing power to this battery continues to supply it
            ///  at the same rate.
            /// </summary>
            [ViewVariables]
            public float MaxEffectiveSupply
            {
                get => _soa != null ? _soa.Batteries[_slot].MaxEffectiveSupply : _maxEffectiveSupply;
                set { if (_soa != null) _soa.Batteries[_slot].MaxEffectiveSupply = value; else _maxEffectiveSupply = value; }
            }

            internal void MarkSupplyDirty()
            {
                _soa?.MarkBatSupplyDirty(_slot);
            }

            internal void Bind(PowerSoA soa, int slot)
            {
                soa.EnsureBatteryCapacity(slot + 1);
                var flags = PowerSoAFlags.BatAlive;
                if (_enabled) flags |= PowerSoAFlags.BatEnabled;
                if (_paused) flags |= PowerSoAFlags.BatPaused;
                if (_canDischarge) flags |= PowerSoAFlags.BatCanDischarge;
                if (_canCharge) flags |= PowerSoAFlags.BatCanCharge;
                if (_supplyingMarked) flags |= PowerSoAFlags.BatSupMarked;
                if (_loadingMarked) flags |= PowerSoAFlags.BatLoadMarked;
                soa.Batteries[slot] = new RawBattery
                {
                    Capacity = _capacity,
                    MaxChargeRate = _maxChargeRate,
                    MaxSupply = _maxSupply,
                    RampTolerance = _supplyRampTolerance,
                    RampRate = _supplyRampRate,
                    Efficiency = _efficiency,
                    RampPosition = _supplyRampPosition,
                    CurrentSupply = _currentSupply,
                    CurrentStorage = _currentStorage,
                    CurrentReceiving = _currentReceiving,
                    LoadingNetworkDemand = _loadingNetworkDemand,
                    AvailableSupply = _availableSupply,
                    DesiredPower = _desiredPower,
                    RampTarget = _supplyRampTarget,
                    MaxEffectiveSupply = _maxEffectiveSupply,
                    Flags = flags,
                };
                soa.BatPrevSupply[slot] = _currentSupply;
                _soa = soa;
                _slot = slot;
                soa.AliveBatteriesDirty = true;
                soa.MarkBatSupplyDirty(slot);
            }

            internal void Unbind()
            {
                if (_soa == null)
                    return;

                ref var b = ref _soa.Batteries[_slot];
                _enabled = (b.Flags & PowerSoAFlags.BatEnabled) != 0;
                _paused = (b.Flags & PowerSoAFlags.BatPaused) != 0;
                _canDischarge = (b.Flags & PowerSoAFlags.BatCanDischarge) != 0;
                _canCharge = (b.Flags & PowerSoAFlags.BatCanCharge) != 0;
                _supplyingMarked = (b.Flags & PowerSoAFlags.BatSupMarked) != 0;
                _loadingMarked = (b.Flags & PowerSoAFlags.BatLoadMarked) != 0;
                _capacity = b.Capacity;
                _maxChargeRate = b.MaxChargeRate;
                _maxSupply = b.MaxSupply;
                _supplyRampTolerance = b.RampTolerance;
                _supplyRampRate = b.RampRate;
                _efficiency = b.Efficiency;
                _supplyRampPosition = b.RampPosition;
                _currentSupply = b.CurrentSupply;
                _currentStorage = b.CurrentStorage;
                _currentReceiving = b.CurrentReceiving;
                _loadingNetworkDemand = b.LoadingNetworkDemand;
                _availableSupply = b.AvailableSupply;
                _desiredPower = b.DesiredPower;
                _supplyRampTarget = b.RampTarget;
                _maxEffectiveSupply = b.MaxEffectiveSupply;
                b.Flags = 0;
                _soa.AliveBatteriesDirty = true;
                _soa = null;
            }
        }

        // Readonly breaks json serialization.
        [SuppressMessage("ReSharper", "FieldCanBeMadeReadOnly.Local")]
        public sealed class Network
        {
            private PowerSoA? _soa;
            private int _slot;
            private float _lastCombinedLoad;
            private float _lastCombinedSupply;
            private float _lastCombinedMaxSupply;

            [ViewVariables] public NodeId Id;

            /// <summary>
            ///     Power generators
            /// </summary>
            [ViewVariables] public List<NodeId> Supplies = new();

            /// <summary>
            ///     Power consumers.
            /// </summary>
            [ViewVariables] public List<NodeId> Loads = new();

            /// <summary>
            ///     Batteries that are draining power from this network (connected to the INPUT port of the battery).
            /// </summary>
            [ViewVariables] public List<NodeId> BatteryLoads = new();

            /// <summary>
            ///     Batteries that are supplying power to this network (connected to the OUTPUT port of the battery).
            /// </summary>
            [ViewVariables] public List<NodeId> BatterySupplies = new();

            /// <summary>
            ///     The total load on the power network as of last tick.
            /// </summary>
            [ViewVariables]
            public float LastCombinedLoad
            {
                get => _soa != null ? _soa.NetStats[_slot].LastCombinedLoad : _lastCombinedLoad;
                set { if (_soa != null) _soa.NetStats[_slot].LastCombinedLoad = value; else _lastCombinedLoad = value; }
            }

            /// <summary>
            ///     Available supply, including both normal supplies and batteries.
            /// </summary>
            [ViewVariables]
            public float LastCombinedSupply
            {
                get => _soa != null ? _soa.NetStats[_slot].LastCombinedSupply : _lastCombinedSupply;
                set { if (_soa != null) _soa.NetStats[_slot].LastCombinedSupply = value; else _lastCombinedSupply = value; }
            }

            /// <summary>
            ///     Theoretical maximum supply, including both normal supplies and batteries.
            /// </summary>
            [ViewVariables]
            public float LastCombinedMaxSupply
            {
                get => _soa != null ? _soa.NetStats[_slot].LastCombinedMaxSupply : _lastCombinedMaxSupply;
                set { if (_soa != null) _soa.NetStats[_slot].LastCombinedMaxSupply = value; else _lastCombinedMaxSupply = value; }
            }

            [ViewVariables] [JsonIgnore] public int Height;

            internal void Bind(PowerSoA soa, int slot)
            {
                soa.EnsureNetCapacity(slot + 1);
                soa.NetStats[slot] = new RawNetworkStats
                {
                    LastCombinedLoad = _lastCombinedLoad,
                    LastCombinedSupply = _lastCombinedSupply,
                    LastCombinedMaxSupply = _lastCombinedMaxSupply,
                };
                _soa = soa;
                _slot = slot;
                soa.TopologyDirty = true;
            }

            internal void Unbind()
            {
                if (_soa == null)
                    return;

                ref var n = ref _soa.NetStats[_slot];
                _lastCombinedLoad = n.LastCombinedLoad;
                _lastCombinedSupply = n.LastCombinedSupply;
                _lastCombinedMaxSupply = n.LastCombinedMaxSupply;
                n = default;
                _soa.TopologyDirty = true;
                _soa = null;
            }
        }
    }
}
