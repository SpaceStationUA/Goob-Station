// SPDX-License-Identifier: AGPL-3.0-or-later
// Capture each input separately so that a cut microphone wire never silences a record.
const rate = 32000;
const size = rate / 50;

class RadioStudio extends AudioWorkletProcessor {
    constructor() {
        super();
        this.port.onmessage = ({ data }) => {
            this.music = data.music;
            this.mic = data.mic;
            this.at = 0;
            this.phase = 0;
            this.lastMusic = this.lastMic = 0;
            this.packet = new DataView(new ArrayBuffer(size * (this.mic ? 4 : 2)));
        };
    }

    process(inputs) {
        if (!this.music && !this.mic)
            return true;

        const music = this.music && inputs[0][0];
        const mic = this.mic && inputs[1][0];
        const length = music?.length || mic?.length || 0;
        for (let i = 0; i < length; i++) {
            const m = music ? music[i] : 0;
            const v = mic ? mic[i] : 0;
            // Integer phase retains fractional samples across render quanta at 44.1 and 48 kHz.
            this.phase += rate;
            while (this.phase >= sampleRate) {
                this.phase -= sampleRate;
                const t = this.phase / rate;
                this.write(this.at, m + (this.lastMusic - m) * t);
                if (this.mic)
                    this.write(size + this.at, v + (this.lastMic - v) * t);
                if (++this.at === size) {
                    const buffer = this.packet.buffer;
                    this.port.postMessage({ buffer, at: currentTime }, [buffer]);
                    this.packet = new DataView(new ArrayBuffer(size * (this.mic ? 4 : 2)));
                    this.at = 0;
                }
            }
            this.lastMusic = m;
            this.lastMic = v;
        }
        return true;
    }

    write(index, value) {
        this.packet.setInt16(index * 2, Math.round(Math.min(1, Math.max(-1, value)) * 32767), true);
    }
}

registerProcessor("radio-studio", RadioStudio);
