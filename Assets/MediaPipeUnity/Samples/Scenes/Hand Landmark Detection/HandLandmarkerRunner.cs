// Copyright (c) 2023 homuler
//
// Use of this source code is governed by an MIT-style
// license that can be found in the LICENSE file or at
// https://opensource.org/licenses/MIT.

using System.Collections;
using Mediapipe.Tasks.Vision.HandLandmarker;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mediapipe.Unity.Sample.HandLandmarkDetection
{
    public class HandLandmarkerRunner : VisionTaskApiRunner<HandLandmarker>
    {
        [SerializeField]
        private HandLandmarkerResultAnnotationController
            _handLandmarkerResultAnnotationController;

        [SerializeField]
        private MathGameManager mathGameManager;

        private Experimental.TextureFramePool _textureFramePool;

        private volatile int latestFingerCount;
        private volatile bool fingerCountPending;
        private volatile bool latestHandDetected;

        public readonly HandLandmarkDetectionConfig config =
            new HandLandmarkDetectionConfig();

        private void Awake()
        {
            if (mathGameManager == null)
            {
                mathGameManager =
                    FindFirstObjectByType<MathGameManager>();
            }
        }

        public override void Stop()
        {
            base.Stop();

            _textureFramePool?.Dispose();
            _textureFramePool = null;
        }

        protected override IEnumerator Run()
        {
            StartCoroutine(ProcessFingerCountOnMainThread());

            Debug.Log($"Delegate = {config.Delegate}");
            Debug.Log($"Image Read Mode = {config.ImageReadMode}");
            Debug.Log($"Running Mode = {config.RunningMode}");
            Debug.Log($"NumHands = {config.NumHands}");
            Debug.Log($"MinHandDetectionConfidence = {config.MinHandDetectionConfidence}");
            Debug.Log($"MinHandPresenceConfidence = {config.MinHandPresenceConfidence}");
            Debug.Log($"MinTrackingConfidence = {config.MinTrackingConfidence}");

            yield return AssetLoader.PrepareAssetAsync(config.ModelPath);

            var options = config.GetHandLandmarkerOptions(
                config.RunningMode ==
                Tasks.Vision.Core.RunningMode.LIVE_STREAM
                    ? OnHandLandmarkDetectionOutput
                    : null
            );

            taskApi = HandLandmarker.CreateFromOptions(
                options,
                GpuManager.GpuResources
            );

            var imageSource = ImageSourceProvider.ImageSource;

            yield return imageSource.Play();

            if (!imageSource.isPrepared)
            {
                Debug.LogError(
                    "Failed to start ImageSource, exiting..."
                );

                yield break;
            }

            _textureFramePool = new Experimental.TextureFramePool(
                imageSource.textureWidth,
                imageSource.textureHeight,
                TextureFormat.RGBA32,
                10
            );

            screen.Initialize(imageSource);

            SetupAnnotationController(
                _handLandmarkerResultAnnotationController,
                imageSource
            );

            var transformationOptions =
                imageSource.GetTransformationOptions();

            var flipHorizontally =
                transformationOptions.flipHorizontally;

            var flipVertically =
                transformationOptions.flipVertically;

            var imageProcessingOptions =
                new Tasks.Vision.Core.ImageProcessingOptions(
                    rotationDegrees:
                        (int)transformationOptions.rotationAngle
                );

            AsyncGPUReadbackRequest req = default;

            var waitUntilReqDone =
                new WaitUntil(() => req.done);

            var waitForEndOfFrame =
                new WaitForEndOfFrame();

            var result =
                HandLandmarkerResult.Alloc(options.numHands);

            var canUseGpuImage =
                SystemInfo.graphicsDeviceType ==
                    GraphicsDeviceType.OpenGLES3 &&
                GpuManager.GpuResources != null;

            using var glContext =
                canUseGpuImage
                    ? GpuManager.GetGlContext()
                    : null;

            while (true)
            {
                if (isPaused)
                {
                    yield return new WaitWhile(() => isPaused);
                }

                if (!_textureFramePool.TryGetTextureFrame(
                    out var textureFrame))
                {
                    yield return new WaitForEndOfFrame();
                    continue;
                }

                Image image;

                switch (config.ImageReadMode)
                {
                    case ImageReadMode.GPU:

                        if (!canUseGpuImage)
                        {
                            throw new System.Exception(
                                "ImageReadMode.GPU is not supported"
                            );
                        }

                        textureFrame.ReadTextureOnGPU(
                            imageSource.GetCurrentTexture(),
                            flipHorizontally,
                            flipVertically
                        );

                        image = textureFrame.BuildGPUImage(glContext);

                        yield return waitForEndOfFrame;

                        break;

                    case ImageReadMode.CPU:

                        yield return waitForEndOfFrame;

                        textureFrame.ReadTextureOnCPU(
                            imageSource.GetCurrentTexture(),
                            flipHorizontally,
                            flipVertically
                        );

                        image = textureFrame.BuildCPUImage();

                        textureFrame.Release();

                        break;

                    case ImageReadMode.CPUAsync:
                    default:

                        req = textureFrame.ReadTextureAsync(
                            imageSource.GetCurrentTexture(),
                            flipHorizontally,
                            flipVertically
                        );

                        yield return waitUntilReqDone;

                        if (req.hasError)
                        {
                            Debug.LogWarning(
                                "Failed to read texture from the image source"
                            );

                            continue;
                        }

                        image = textureFrame.BuildCPUImage();

                        textureFrame.Release();

                        break;
                }

                switch (taskApi.runningMode)
                {
                    case Tasks.Vision.Core.RunningMode.IMAGE:

                        if (taskApi.TryDetect(
                            image,
                            imageProcessingOptions,
                            ref result))
                        {
                            _handLandmarkerResultAnnotationController
                                .DrawNow(result);
                        }
                        else
                        {
                            _handLandmarkerResultAnnotationController
                                .DrawNow(default);
                        }

                        break;

                    case Tasks.Vision.Core.RunningMode.VIDEO:

                        if (taskApi.TryDetectForVideo(
                            image,
                            GetCurrentTimestampMillisec(),
                            imageProcessingOptions,
                            ref result))
                        {
                            _handLandmarkerResultAnnotationController
                                .DrawNow(result);
                        }
                        else
                        {
                            _handLandmarkerResultAnnotationController
                                .DrawNow(default);
                        }

                        break;

                    case Tasks.Vision.Core.RunningMode.LIVE_STREAM:

                        taskApi.DetectAsync(
                            image,
                            GetCurrentTimestampMillisec(),
                            imageProcessingOptions
                        );

                        break;
                }
            }
        }

        // Process finger count on Unity's main thread
        private IEnumerator ProcessFingerCountOnMainThread()
        {
            while (true)
            {
                if (fingerCountPending)
                {
                    fingerCountPending = false;

                    int count = latestFingerCount;
                    bool handDetected = latestHandDetected;

                    if (handDetected && mathGameManager != null)
                    {
                        mathGameManager.CheckAnswer(count);
                    }
                }

                yield return null;
            }
        }

        // Finger counting callback
        private void OnHandLandmarkDetectionOutput(
            HandLandmarkerResult result,
            Image image,
            long timestamp)
        {
            int fingerCount = 0;

            bool handDetected =
                result.handLandmarks != null &&
                result.handLandmarks.Count > 0;

            if (handDetected)
            {
                var landmarks =
                    result.handLandmarks[0].landmarks;

                // Index finger
                if (landmarks[8].y < landmarks[6].y - 0.04f)
                {
                    fingerCount++;
                }

                // Middle finger
                if (landmarks[12].y < landmarks[10].y - 0.04f)
                {
                    fingerCount++;
                }

                // Ring finger
                if (landmarks[16].y < landmarks[14].y - 0.04f)
                {
                    fingerCount++;
                }

                // Pinky
                if (landmarks[20].y < landmarks[18].y - 0.04f)
                {
                    fingerCount++;
                }

                // Thumb
                float thumbTipDistance =
                    System.Math.Abs(
                        landmarks[4].x - landmarks[2].x
                    );

                float thumbJointDistance =
                    System.Math.Abs(
                        landmarks[3].x - landmarks[2].x
                    );

                if (thumbTipDistance >
                    thumbJointDistance + 0.04f)
                {
                    fingerCount++;
                }
            }

            // Send data to Unity's main thread
            latestFingerCount = fingerCount;
            latestHandDetected = handDetected;
            fingerCountPending = true;

            _handLandmarkerResultAnnotationController
                .DrawLater(result);
        }
    }
}