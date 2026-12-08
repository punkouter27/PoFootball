using System;
using Unity.InferenceEngine;
using UnityEngine;

namespace PoFootball.Agents
{
    /// <summary>
    /// Team-batched local Sentis ONNX inference worker (#18).
    /// Evaluates up to MAX_BATCH agent observations in a single forward pass on CPU
    /// with WebGL-safe disposal order (worker disposed before backing tensors to avoid
    /// WebGL IL2CPP ITensorData.get_backendType finalizer faults).
    /// Equivalent to UE 5.8 NNE::IModelInstanceCPU batched [22, obs] &amp; .NET 10 ort-web worker.
    /// </summary>
    internal sealed class Agent_BatchedInferenceWorker : IDisposable
    {
        private const string OBSERVATION_INPUT = "obs_0";
        private const string CONTINUOUS_OUTPUT = "continuous_actions";

        private readonly int _maxBatch;
        private readonly int _obsSize;
        private readonly float[] _flatInput;

        private Worker _worker;
        private Tensor<float> _inputTensor;
        private bool _failed;

        private Agent_BatchedInferenceWorker(int maxBatch, int obsSize)
        {
            _maxBatch = Mathf.Max(1, maxBatch);
            _obsSize = Mathf.Max(1, obsSize);
            _flatInput = new float[_maxBatch * _obsSize];
        }

        internal static Agent_BatchedInferenceWorker Create(ModelAsset asset, int maxBatch, int obsSize)
        {
            if (asset == null)
            {
                return null;
            }

            Agent_BatchedInferenceWorker instance = new Agent_BatchedInferenceWorker(maxBatch, obsSize);
            try
            {
                Model model = ModelLoader.Load(asset);
                instance._worker = new Worker(model, BackendType.CPU);
                instance._inputTensor = new Tensor<float>(new TensorShape(instance._maxBatch, instance._obsSize));
                return instance;
            }
            catch (Exception)
            {
                instance.Dispose();
                return null;
            }
        }

        internal void SetRow(int batchRow, float[] observation)
        {
            if (batchRow < 0 || batchRow >= _maxBatch || observation == null)
            {
                return;
            }

            int copyLen = Mathf.Min(_obsSize, observation.Length);
            Array.Copy(observation, 0, _flatInput, batchRow * _obsSize, copyLen);
        }

        internal bool TryEvaluate(float[] outContinuousActions, int actionsPerRow)
        {
            if (_failed || _worker == null || _inputTensor == null || outContinuousActions == null)
            {
                return false;
            }

            try
            {
                _inputTensor.Upload(_flatInput);
                _worker.SetInput(OBSERVATION_INPUT, _inputTensor);
                _worker.Schedule();

                Tensor output = _worker.PeekOutput(CONTINUOUS_OUTPUT);
                using (Tensor<float> readback = output.ReadbackAndClone() as Tensor<float>)
                {
                    if (readback == null)
                    {
                        return false;
                    }

                    int needed = Mathf.Min(outContinuousActions.Length, _maxBatch * actionsPerRow);
                    int available = Mathf.Min(needed, readback.count);
                    for (int index = 0; index < available; index++)
                    {
                        outContinuousActions[index] = readback[index];
                    }

                    return true;
                }
            }
            catch (Exception)
            {
                _failed = true;
                return false;
            }
        }

        public void Dispose()
        {
            // Dispose worker before tensors for WebGL IL2CPP finalizer safety.
            _worker?.Dispose();
            _inputTensor?.Dispose();
            _worker = null;
            _inputTensor = null;
        }
    }
}
