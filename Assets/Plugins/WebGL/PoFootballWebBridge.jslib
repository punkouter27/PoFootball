mergeInto(LibraryManager.library, {
  PoFootball_SpeakText: function (textPtr, rate, pitch) {
    try {
      if (typeof window === "undefined" || !("speechSynthesis" in window)) {
        return;
      }
      var text = UTF8ToString(textPtr);
      if (!text) {
        return;
      }
      window.speechSynthesis.cancel();
      var utterance = new SpeechSynthesisUtterance(text);
      utterance.rate = Math.max(0.5, Math.min(2.0, rate || 1.05));
      utterance.pitch = Math.max(0.5, Math.min(2.0, pitch || 1.0));
      window.speechSynthesis.speak(utterance);
    } catch (e) {}
  },

  PoFootball_StopSpeech: function () {
    try {
      if (typeof window !== "undefined" && "speechSynthesis" in window) {
        window.speechSynthesis.cancel();
      }
    } catch (e) {}
  },

  PoFootball_CopyToClipboard: function (textPtr) {
    try {
      var text = UTF8ToString(textPtr);
      if (typeof navigator !== "undefined" && navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text);
      }
    } catch (e) {}
  },

  PoFootball_GetQueryParam: function (namePtr) {
    try {
      if (typeof window === "undefined" || !window.location) {
        return 0;
      }
      var name = UTF8ToString(namePtr);
      var params = new URLSearchParams(window.location.search || "");
      var value = params.get(name) || "";
      var len = lengthBytesUTF8(value) + 1;
      var buf = _malloc(len);
      stringToUTF8(value, buf, len);
      return buf;
    } catch (e) {
      return 0;
    }
  },

  PoFootball_WebAudio_Init: function () {
    try {
      if (typeof window === "undefined") {
        return;
      }
      if (window._poAudioState) {
        return;
      }
      var AudioCtx = window.AudioContext || window.webkitAudioContext;
      if (!AudioCtx) {
        return;
      }
      var ctx = new AudioCtx();
      var bufferSize = ctx.sampleRate * 2;
      var noiseBuffer = ctx.createBuffer(1, bufferSize, ctx.sampleRate);
      var data = noiseBuffer.getChannelData(0);
      var b0 = 0, b1 = 0, b2 = 0;
      for (var i = 0; i < bufferSize; i++) {
        var white = Math.random() * 2 - 1;
        b0 = 0.99765 * b0 + white * 0.0990460;
        b1 = 0.96300 * b1 + white * 0.2965164;
        b2 = 0.57000 * b2 + white * 1.0526913;
        data[i] = (b0 + b1 + b2 + white * 0.1848) * 0.08;
      }
      var source = ctx.createBufferSource();
      source.buffer = noiseBuffer;
      source.loop = true;

      var filter = ctx.createBiquadFilter();
      filter.type = "bandpass";
      filter.frequency.value = 650;
      filter.Q.value = 1.1;

      var gain = ctx.createGain();
      gain.gain.value = 0.0;

      source.connect(filter);
      filter.connect(gain);
      gain.connect(ctx.destination);
      source.start();

      window._poAudioState = { ctx: ctx, source: source, filter: filter, gain: gain };
    } catch (e) {}
  },

  PoFootball_WebAudio_Update: function (crowdExcitement, windIntensity, masterGain, reverbWet) {
    try {
      var st = window._poAudioState;
      if (!st) {
        return;
      }
      if (st.ctx.state === "suspended") {
        st.ctx.resume();
      }
      var now = st.ctx.currentTime;
      var freq = 420 + (crowdExcitement * 780) + (windIntensity * 260) + (reverbWet * 120);
      st.filter.frequency.setTargetAtTime(freq, now, 0.12);
      var level = Math.max(0, Math.min(0.18, (0.04 + crowdExcitement * 0.08 + windIntensity * 0.05) * masterGain));
      st.gain.gain.setTargetAtTime(level, now, 0.12);
    } catch (e) {}
  },

  PoFootball_WebAudio_Dispose: function () {
    try {
      var st = window._poAudioState;
      if (!st) {
        return;
      }
      st.source.stop();
      st.ctx.close();
      window._poAudioState = null;
    } catch (e) {}
  }
});
