// Resample the actual AudioContext clock (often 44.1/48 kHz) to PCM16LE mono8k.
// Weighted sample intervals preserve phase across render quanta and silence the output.
class PcmCapture extends AudioWorkletProcessor{
 constructor(){super();this.ratio=sampleRate/8000;this.sum=0;this.weight=0;this.offset=0;this.frame=new ArrayBuffer(320);this.pcm=new DataView(this.frame);}
 emit(sample){sample=Math.max(-1,Math.min(1,sample));this.pcm.setInt16(this.offset++*2,Math.round(sample*(sample<0?32768:32767)),true);if(this.offset===160){this.port.postMessage(this.frame,[this.frame]);this.frame=new ArrayBuffer(320);this.pcm=new DataView(this.frame);this.offset=0;}}
 process(inputs,outputs){for(const output of outputs)for(const channel of output)channel.fill(0);const channels=inputs[0];if(!channels?.length)return true;
  for(let i=0;i<channels[0].length;i++){let value=0;for(const channel of channels)value+=channel[i]||0;value/=channels.length;let remaining=1;
   while(remaining>1e-9){const part=Math.min(remaining,this.ratio-this.weight);this.sum+=value*part;this.weight+=part;remaining-=part;if(this.weight>=this.ratio-1e-9){this.emit(this.sum/this.ratio);this.sum=0;this.weight=0;}}
  }return true;
 }
}
registerProcessor('pcm-capture',PcmCapture);
