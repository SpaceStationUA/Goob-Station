// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Buffers.Binary;
using Content.Goobstation.Server.VoiceChat;
using Content.Goobstation.Shared.VoiceChat;
using Content.Shared._Pirate.StationRadio;

namespace Content.Pirate.Server.Radio;

/// <summary>Mix once per transmitter. Honor music and microphone wires independently.</summary>
public sealed class RadioStudioMixer
{
    private int _predictor;
    private int _index;
    private float _musicLevel = 1f;
    private int _hold;

    public byte[] Mix(ReadOnlySpan<byte> input, float music, float voice, float master)
    {
        var lane = RadioStudioFeed.LaneBytes;
        var microphone = input.Length > lane && voice > 0;
        if (microphone)
        {
            // Hold between syllables instead of repeatedly raising the music during a sentence.
            for (var i = lane; i < input.Length; i += 2)
            {
                if (Math.Abs((int) BinaryPrimitives.ReadInt16LittleEndian(input[i..])) < 1200)
                    continue;

                _hold = 14;
                break;
            }
        }

        if (!microphone)
            _hold = 0;

        var target = _hold > 0 ? 0.26f : 1f;
        var rate = _hold > 0 ? 0.0018f : 0.00012f;
        if (_hold > 0)
            _hold--;

        Span<short> samples = stackalloc short[MsgRadioStudioFrame.Samples];
        for (var i = 0; i < samples.Length; i++)
        {
            _musicLevel += (target - _musicLevel) * rate;
            var sample = BinaryPrimitives.ReadInt16LittleEndian(input[(2 * i)..]) * music * _musicLevel;
            if (microphone)
                sample += BinaryPrimitives.ReadInt16LittleEndian(input[(lane + 2 * i)..]) * voice;
            samples[i] = (short) Math.Clamp(sample * master, short.MinValue, short.MaxValue);
        }

        var result = new byte[MsgRadioStudioFrame.EncodedBytes];
        VoiceFormats.Encode(samples, 4, ref _predictor, ref _index, result);
        return result;
    }
}
