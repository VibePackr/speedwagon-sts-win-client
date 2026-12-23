// Runs only while the user is holding the talk button. This processor
// never writes to the output. Send short mono blocks to the page for resampling.
class TurnRecorder extends AudioWorkletProcessor {
  constructor() {
    super();
    this.block = new Float32Array(512);
    this.used = 0;
  }
  process(inputs) {
    const mono = inputs[0]?.[0];
    if (mono) for (const sample of mono) {
      this.block[this.used++] = sample;
      if (this.used === this.block.length) {
        this.port.postMessage(this.block, [this.block.buffer]);
        this.block = new Float32Array(512);
        this.used = 0;
      }
    }
    return true;
  }
}
registerProcessor('turn-recorder', TurnRecorder);
