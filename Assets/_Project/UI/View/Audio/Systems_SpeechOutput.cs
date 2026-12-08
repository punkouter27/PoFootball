using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PoFootball.Views
{
    /// <summary>
    /// Cross-platform play-by-play voice output (#15):
    /// - Android: device TextToSpeech via explicit JNI signature.
    /// - WebGL: Browser Web Speech API (window.speechSynthesis) via PoFootballWebBridge.jslib.
    /// - Desktop/Editor: safe silent no-op unless an external voice sink is bound.
    /// Supports Play-by-Play vs. Color Analyst pitch/rate inflection.
    /// </summary>
    public sealed class Systems_SpeechOutput : IDisposable
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void PoFootball_SpeakText(string text, float rate, float pitch);

        [DllImport("__Internal")]
        private static extern void PoFootball_StopSpeech();
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        private const int QUEUE_FLUSH = 0;
        private const int SUCCESS = 0;

        private AndroidJavaObject _engine;
        private IntPtr _speakMethod;
        private volatile bool _ready;
        private int _utterance;
        private bool _started;

        private sealed class InitListener : AndroidJavaProxy
        {
            private readonly Systems_SpeechOutput _owner;

            public InitListener(Systems_SpeechOutput owner)
                : base("android.speech.tts.TextToSpeech$OnInitListener")
            {
                _owner = owner;
            }

            public void onInit(int status)
            {
                _owner._ready = status == SUCCESS;
            }
        }
#endif

        private bool _failed;

        public void Speak(string line, bool analystInflection = false)
        {
            if (_failed || string.IsNullOrEmpty(line) || !Systems_BroadcastSettings.Speech)
            {
                return;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                float rate = analystInflection ? 1.02f : 1.12f;
                float pitch = analystInflection ? 0.92f : 1.04f;
                PoFootball_SpeakText(line, rate, pitch);
            }
            catch (Exception)
            {
                _failed = true;
            }
#elif UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (!_started)
                {
                    Start();
                    return;
                }

                if (!_ready || _engine == null)
                {
                    return;
                }

                IntPtr text = AndroidJNI.NewStringUTF(line);
                IntPtr id = AndroidJNI.NewStringUTF("pof" + (++_utterance));

                jvalue[] args = new jvalue[4];
                args[0].l = text;
                args[1].i = QUEUE_FLUSH;
                args[2].l = IntPtr.Zero;
                args[3].l = id;

                AndroidJNI.CallIntMethod(_engine.GetRawObject(), _speakMethod, args);
                AndroidJNI.DeleteLocalRef(text);
                AndroidJNI.DeleteLocalRef(id);
            }
            catch (Exception exception)
            {
                _failed = true;
                Debug.LogWarning("[PoFootball] Speech is off for this session: " + exception.Message);
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private void Start()
        {
            _started = true;

            using (AndroidJavaClass player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                _engine = new AndroidJavaObject(
                    "android.speech.tts.TextToSpeech", activity, new InitListener(this));
            }

            using (AndroidJavaClass engineClass = new AndroidJavaClass("android.speech.tts.TextToSpeech"))
            {
                _speakMethod = AndroidJNI.GetMethodID(
                    engineClass.GetRawClass(),
                    "speak",
                    "(Ljava/lang/CharSequence;ILandroid/os/Bundle;Ljava/lang/String;)I");
            }
        }
#endif

        public void Dispose()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                PoFootball_StopSpeech();
            }
            catch (Exception)
            {
            }
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (_engine != null)
            {
                try
                {
                    _engine.Call("shutdown");
                }
                catch (Exception)
                {
                }

                _engine.Dispose();
                _engine = null;
            }
#endif
        }
    }
}
