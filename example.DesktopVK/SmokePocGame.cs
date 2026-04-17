using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Example.DesktopVK;

public sealed class SmokePocGame : Game
{
    private const int ShadowMapSize = 4096;
    private const float FixedSmokeIntensity = 1.0f;
    private const float PrewarmLifetimeFraction = 0.75f;
    private const int SmokeEffectTypeId = 1;
    private const int SmokePieceId = 1;
    private const int SmokeAnchorIndex = 0;

    private static readonly SmokeVolumeDefinition SmokeDefinition = new(
        Height: 1.0f,
        BaseWidth: 0.12f,
        TopWidth: 0.30f,
        LeanDistance: 0.06f,
        BaseColor: new Vector4(0.72f, 0.64f, 0.56f, 0.88f),
        TopColor: new Vector4(0.94f, 0.91f, 0.88f, 0.70f),
        NoiseScale: 0.72f,
        LifetimeSeconds: 8.0f,
        SpawnIntervalSeconds: 0.75f,
        BillboardHeightStartScale: 1.75f,
        BillboardHeightEndScale: 1.18f,
        ShellSpreadStart: 0.02f,
        ShellSpreadEnd: 0.12f,
        IntensityFadeFraction: 0.82f,
        CrossCount: 3
    );

    private static readonly Vector3 SmokeAnchorWorldPosition = new(0f, 0f, 0.7f);
    private static readonly Color ClearColor = new(4, 4, 5);

    private readonly GraphicsDeviceManager _graphics;
    private readonly List<SmokeBillow> _billows = [];
    private readonly List<SmokeParticleVertex> _vertices = [];
    private readonly List<short> _indices = [];
    private readonly DepthStencilState _particleDepthReadState = new()
    {
        DepthBufferEnable = true,
        DepthBufferWriteEnable = false,
    };
    private readonly RasterizerState _particleRasterizerState = new() { CullMode = CullMode.None };

    private Effect _smokeEffect = null!;
    private SpriteBatch _spriteBatch = null!;
    private RenderTarget2D _sceneRenderTarget = null!;
    private RenderTarget2D _shadowMapRenderTarget = null!;
    private Matrix _view;
    private Matrix _projection;
    private float _presentationTimeSeconds;
    private float _nextSpawnTimeSeconds;

    public SmokePocGame()
    {
        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "Smoke Effect POC";
        _graphics.PreferredBackBufferWidth = 1280;
        _graphics.PreferredBackBufferHeight = 720;
        _graphics.SynchronizeWithVerticalRetrace = true;
        _view = Matrix.CreateLookAt(
            new Vector3(2.5f, -3.1f, 1.8f),
            new Vector3(0f, 0f, 1.15f),
            Vector3.Up
        );
    }

    protected override void LoadContent()
    {
        _smokeEffect = Content.Load<Effect>("Shaders/Particles/ParticleVolumeEffect");
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _sceneRenderTarget = CreateSceneRenderTarget(
            GraphicsDevice.PresentationParameters.BackBufferWidth,
            GraphicsDevice.PresentationParameters.BackBufferHeight
        );
        _shadowMapRenderTarget = CreateShadowMapRenderTarget();
        UpdateProjectionMatrix();
        PrewarmSmoke();
    }

    protected override void UnloadContent()
    {
        _shadowMapRenderTarget.Dispose();
        _sceneRenderTarget.Dispose();
        _spriteBatch.Dispose();
        _particleRasterizerState.Dispose();
        _particleDepthReadState.Dispose();

        base.UnloadContent();
    }

    protected override void Update(GameTime gameTime)
    {
        if (Keyboard.GetState().IsKeyDown(Keys.Escape))
        {
            Exit();
        }

        _presentationTimeSeconds += (float)gameTime.ElapsedGameTime.TotalSeconds;
        SpawnBillows();
        PruneExpiredBillows();

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        EnsureSceneRenderTargetMatchesBackBuffer();
        UpdateProjectionMatrix();
        BuildSmokeGeometry();

        RenderFrame();

        base.Draw(gameTime);
    }

    private void RenderFrame()
    {
        Viewport originalViewport = GraphicsDevice.Viewport;

        RenderShadowPass();
        RenderScenePass();
        PresentToBackBuffer(originalViewport);
    }

    private void RenderShadowPass()
    {
        GraphicsDevice.SetRenderTarget(_shadowMapRenderTarget);
        GraphicsDevice.Clear(Color.White);
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.SamplerStates[0] = SamplerState.PointWrap;
    }

    private void RenderScenePass()
    {
        GraphicsDevice.SetRenderTarget(_sceneRenderTarget);
        GraphicsDevice.Viewport = new Viewport(
            0,
            0,
            _sceneRenderTarget.Width,
            _sceneRenderTarget.Height
        );
        GraphicsDevice.Clear(
            ClearOptions.Target | ClearOptions.DepthBuffer,
            Color.CornflowerBlue,
            1f,
            0
        );
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.SamplerStates[0] = SamplerState.PointWrap;
        GraphicsDevice.SamplerStates[1] = SamplerState.PointClamp;

        if (_vertices.Count > 0 && _indices.Count > 0)
        {
            DrawSmokeParticles();
        }
    }

    private void DrawSmokeParticles()
    {
        GraphicsDevice.BlendState = BlendState.NonPremultiplied;
        GraphicsDevice.DepthStencilState = _particleDepthReadState;
        GraphicsDevice.RasterizerState = _particleRasterizerState;

        _smokeEffect.Parameters["View"]?.SetValue(_view);
        _smokeEffect.Parameters["Projection"]?.SetValue(_projection);
        _smokeEffect.Parameters["PresentationTimeSeconds"]?.SetValue(_presentationTimeSeconds);
        _smokeEffect.Parameters["ParticleBaseColor"]?.SetValue(SmokeDefinition.BaseColor);
        _smokeEffect.Parameters["ParticleTopColor"]?.SetValue(SmokeDefinition.TopColor);

        SmokeParticleVertex[] vertices = _vertices.ToArray();
        short[] indices = _indices.ToArray();
        foreach (EffectPass pass in _smokeEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserIndexedPrimitives(
                PrimitiveType.TriangleList,
                vertices,
                0,
                vertices.Length,
                indices,
                0,
                indices.Length / 3
            );
        }
    }

    private void PresentToBackBuffer(Viewport originalViewport)
    {
        GraphicsDevice.SetRenderTarget(null);
        GraphicsDevice.Viewport = originalViewport;
        GraphicsDevice.Clear(Color.Black);

        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.Opaque,
            SamplerState.PointClamp,
            null,
            null
        );
        _spriteBatch.Draw(
            _sceneRenderTarget,
            new Rectangle(0, 0, originalViewport.Width, originalViewport.Height),
            Color.White
        );
        _spriteBatch.End();
    }

    private void UpdateProjectionMatrix()
    {
        float aspectRatio = MathF.Max(
            0.1f,
            GraphicsDevice.PresentationParameters.BackBufferWidth
                / (float)Math.Max(1, GraphicsDevice.PresentationParameters.BackBufferHeight)
        );
        _projection = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(34f),
            aspectRatio,
            0.05f,
            20f
        );
    }

    private RenderTarget2D CreateSceneRenderTarget(int width, int height)
    {
        return new RenderTarget2D(
            GraphicsDevice,
            Math.Max(1, width),
            Math.Max(1, height),
            false,
            SurfaceFormat.Color,
            DepthFormat.Depth24,
            0,
            RenderTargetUsage.DiscardContents
        );
    }

    private RenderTarget2D CreateShadowMapRenderTarget()
    {
        return new RenderTarget2D(
            GraphicsDevice,
            ShadowMapSize,
            ShadowMapSize,
            false,
            SurfaceFormat.Single,
            DepthFormat.Depth24,
            0,
            RenderTargetUsage.DiscardContents
        );
    }

    private void EnsureSceneRenderTargetMatchesBackBuffer()
    {
        int backBufferWidth = Math.Max(1, GraphicsDevice.PresentationParameters.BackBufferWidth);
        int backBufferHeight = Math.Max(1, GraphicsDevice.PresentationParameters.BackBufferHeight);
        if (
            _sceneRenderTarget.Width == backBufferWidth
            && _sceneRenderTarget.Height == backBufferHeight
        )
        {
            return;
        }

        _sceneRenderTarget.Dispose();
        _sceneRenderTarget = CreateSceneRenderTarget(backBufferWidth, backBufferHeight);
    }

    private void PrewarmSmoke()
    {
        _billows.Clear();

        float prewarmStartTimeSeconds = -SmokeDefinition.LifetimeSeconds * PrewarmLifetimeFraction;
        for (
            float spawnTimeSeconds = prewarmStartTimeSeconds;
            spawnTimeSeconds <= 0f;
            spawnTimeSeconds += SmokeDefinition.SpawnIntervalSeconds
        )
        {
            _billows.Add(CreateBillow(spawnTimeSeconds, FixedSmokeIntensity));
        }

        _nextSpawnTimeSeconds = SmokeDefinition.SpawnIntervalSeconds;
    }

    private void SpawnBillows()
    {
        while (_nextSpawnTimeSeconds <= _presentationTimeSeconds)
        {
            _billows.Add(CreateBillow(_nextSpawnTimeSeconds, FixedSmokeIntensity));
            _nextSpawnTimeSeconds += SmokeDefinition.SpawnIntervalSeconds;
        }
    }

    private void PruneExpiredBillows()
    {
        _billows.RemoveAll(billow =>
            (_presentationTimeSeconds - billow.SpawnTimeSeconds) >= SmokeDefinition.LifetimeSeconds
        );
    }

    private void BuildSmokeGeometry()
    {
        _vertices.Clear();
        _indices.Clear();

        Matrix inverseView = Matrix.Invert(_view);
        Vector3 cameraRight = Vector3.Normalize(
            Vector3.TransformNormal(Vector3.Right, inverseView)
        );
        Vector3 cameraUp = Vector3.Normalize(Vector3.TransformNormal(Vector3.Up, inverseView));

        foreach (SmokeBillow billow in _billows)
        {
            float ageSeconds = MathF.Max(0f, _presentationTimeSeconds - billow.SpawnTimeSeconds);
            float ageFraction = MathHelper.Clamp(
                ageSeconds / SmokeDefinition.LifetimeSeconds,
                0f,
                1f
            );
            if (ageFraction >= 1f)
            {
                continue;
            }

            Vector2 driftDirection = Vector2.Normalize(
                new Vector2(
                    MathF.Cos((billow.Seed * MathHelper.TwoPi) + 0.9f),
                    MathF.Sin((billow.Seed * MathHelper.TwoPi) + 0.9f)
                )
            );
            float upwardOffset = SmokeDefinition.Height * ageFraction;
            Vector3 billowCenter =
                billow.AnchorWorldPosition
                + new Vector3(
                    driftDirection.X
                        * SmokeDefinition.LeanDistance
                        * (0.18f + (ageFraction * 0.92f)),
                    driftDirection.Y
                        * SmokeDefinition.LeanDistance
                        * (0.18f + (ageFraction * 0.92f)),
                    upwardOffset
                );
            float baseRadius = MathHelper.Lerp(
                SmokeDefinition.BaseWidth * 0.90f,
                SmokeDefinition.TopWidth * 1.06f,
                ageFraction
            );
            float lobeStrength = MathF.Max(
                0f,
                MathF.Sin((ageFraction * MathHelper.TwoPi * 1.9f) + (billow.Seed * 8.4f))
            );
            float billowRadius = baseRadius * (1.0f + (lobeStrength * 0.28f));
            float billowHeight =
                billowRadius
                * MathHelper.Lerp(
                    SmokeDefinition.BillboardHeightStartScale,
                    SmokeDefinition.BillboardHeightEndScale,
                    ageFraction
                );
            float billowIntensity =
                billow.Intensity * (1.0f - (ageFraction * SmokeDefinition.IntensityFadeFraction));
            if (billowIntensity <= 0.001f)
            {
                continue;
            }

            float lateralSpread =
                billowRadius
                * MathHelper.Lerp(
                    SmokeDefinition.ShellSpreadStart,
                    SmokeDefinition.ShellSpreadEnd,
                    ageFraction
                );
            for (int shellIndex = 0; shellIndex < SmokeDefinition.CrossCount; shellIndex++)
            {
                float shellFraction =
                    shellIndex / (float)Math.Max(SmokeDefinition.CrossCount - 1, 1);
                float shellRotation =
                    (billow.Seed * MathHelper.TwoPi)
                    + ((shellIndex * MathHelper.TwoPi) / SmokeDefinition.CrossCount);
                Vector3 shellOffset = new(
                    MathF.Cos(shellRotation) * lateralSpread * shellFraction,
                    MathF.Sin(shellRotation) * lateralSpread * shellFraction,
                    (shellFraction - 0.5f) * billowHeight * 0.08f
                );
                float shellScale = MathHelper.Lerp(1.0f, 0.76f, shellFraction);
                float shellSeed = (shellIndex + 1f) / (SmokeDefinition.CrossCount + 1f);
                AddBillboard(
                    billowCenter + shellOffset,
                    cameraRight,
                    cameraUp,
                    billowRadius * shellScale,
                    billowHeight * shellScale,
                    new Vector4(
                        billowIntensity,
                        billow.Seed + shellSeed,
                        ageFraction,
                        SmokeDefinition.NoiseScale
                    )
                );
            }
        }
    }

    private void AddBillboard(
        Vector3 center,
        Vector3 rightAxis,
        Vector3 upAxis,
        float halfWidth,
        float halfHeight,
        Vector4 particleData
    )
    {
        if (_vertices.Count > short.MaxValue - 4)
        {
            return;
        }

        Vector3 rightOffset = rightAxis * halfWidth;
        Vector3 upOffset = upAxis * halfHeight;
        Vector3 bottomLeft = center - rightOffset - upOffset;
        Vector3 bottomRight = center + rightOffset - upOffset;
        Vector3 topRight = center + rightOffset + upOffset;
        Vector3 topLeft = center - rightOffset + upOffset;

        short startIndex = (short)_vertices.Count;
        _vertices.Add(new SmokeParticleVertex(bottomLeft, new Vector2(0f, 1f), particleData));
        _vertices.Add(new SmokeParticleVertex(bottomRight, new Vector2(1f, 1f), particleData));
        _vertices.Add(new SmokeParticleVertex(topRight, new Vector2(1f, 0f), particleData));
        _vertices.Add(new SmokeParticleVertex(topLeft, new Vector2(0f, 0f), particleData));

        _indices.Add(startIndex);
        _indices.Add((short)(startIndex + 1));
        _indices.Add((short)(startIndex + 2));
        _indices.Add(startIndex);
        _indices.Add((short)(startIndex + 2));
        _indices.Add((short)(startIndex + 3));
    }

    private static SmokeBillow CreateBillow(float spawnTimeSeconds, float intensity)
    {
        float baseSeed = GetDeterministicSeed(SmokePieceId, SmokeEffectTypeId, SmokeAnchorIndex);
        float seededTime = (spawnTimeSeconds * 0.61f) + (baseSeed * 17.3f);
        float seed = seededTime - MathF.Floor(seededTime);
        return new SmokeBillow(SmokeAnchorWorldPosition, spawnTimeSeconds, seed, intensity);
    }

    private static float GetDeterministicSeed(int pieceId, int effectTypeId, int anchorIndex)
    {
        uint hash =
            ((uint)pieceId * 747796405u)
            + (((uint)effectTypeId + 1u) * 2891336453u)
            + ((uint)(anchorIndex + 1) * 1181783497u);
        hash = ((hash >> 16) ^ hash) * 2246822519u;
        hash = ((hash >> 13) ^ hash) * 3266489917u;
        hash = (hash >> 16) ^ hash;
        return (hash & 0x00FFFFFFu) / 16777215f;
    }

    private readonly record struct SmokeBillow(
        Vector3 AnchorWorldPosition,
        float SpawnTimeSeconds,
        float Seed,
        float Intensity
    );

    private readonly record struct SmokeVolumeDefinition(
        float Height,
        float BaseWidth,
        float TopWidth,
        float LeanDistance,
        Vector4 BaseColor,
        Vector4 TopColor,
        float NoiseScale,
        float LifetimeSeconds,
        float SpawnIntervalSeconds,
        float BillboardHeightStartScale,
        float BillboardHeightEndScale,
        float ShellSpreadStart,
        float ShellSpreadEnd,
        float IntensityFadeFraction,
        int CrossCount
    );
}

[StructLayout(LayoutKind.Sequential)]
public struct SmokeParticleVertex : IVertexType
{
    public static readonly VertexDeclaration VertexDeclaration = new(
        new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
        new VertexElement(12, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
        new VertexElement(20, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1)
    );

    public Vector3 Position;
    public Vector2 TextureCoordinate;
    public Vector4 ParticleData;

    VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;

    public SmokeParticleVertex(Vector3 position, Vector2 textureCoordinate, Vector4 particleData)
    {
        Position = position;
        TextureCoordinate = textureCoordinate;
        ParticleData = particleData;
    }
}
