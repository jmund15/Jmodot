namespace Jmodot.Implementation.Input;

using System.Collections.Generic;
using Core.Input;
using Jmodot.Core.Shared.Attributes;
using Shared;
using GCol = Godot.Collections;
using Input = Godot.Input;

[GlobalClass]
public partial class PlayerIntentSource : IntentSourceNode
{
    // Dictionary for _Process consumers (e.g., UI). Rebuilt every frame.
    private Dictionary<InputAction, IntentData> _processIntents = new();

    // Dictionary for _PhysicsProcess consumers. Acts as a buffer.
    private Dictionary<InputAction, IntentData> _physicsIntents = new();

    // --- The Physics "Staging" Buffer ---
    // _Process writes into this buffer. _PhysicsProcess copies it to _physicsIntents.
    private readonly Dictionary<InputAction, IntentData> _physicsBuffer = new();

    // Reusable list for clearing transient actions — avoids per-frame allocation.
    private readonly List<InputAction> _actionsToClear = new();

    // This is now a unified, data-driven system. No more special-casing movement.
    /// <summary>Buttons read when no input profile is set. A profile replaces this list.</summary>
    [ExportGroup("Action Bindings")]
    [Export]
    private GCol.Array<ActionBinding> _actionBindings = new();

    /// <summary>Sticks and direction keys read when no input profile is set. A profile replaces this list.</summary>
    [Export] private GCol.Array<VectorBindingBase> _vectorBindings = new();
    /// <summary>The control scheme applied at start. Empty waits for the game to hand one over.</summary>
    [Export] private InputMappingProfile? _inputProfile;

    private bool _isActive = true;

    /// <summary>Off: the player's input is ignored, and both intent snapshots are empty.</summary>
    [Export]
    public bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            if (!value) { ClearIntents(); }
        }
    }

    private Node? _owner;

    // Unset until the source is ready, so a source polled by hand before then is not held back.
    private ulong? _givenControlsInFrame;

    // C3: last applied profile reference, exposed for UI/HUD systems that need
    // to resolve bindings to on-screen prompts (InputPromptResolver consumers).
    private InputMappingProfile? _currentProfile;

    /// <summary>
    /// The <see cref="InputMappingProfile"/> most recently passed to
    /// <see cref="ApplyMappingProfile"/>. Read by UI systems that render on-screen
    /// prompts (C3) — the profile is the canonical source of which Godot InputMap
    /// action corresponds to which abstract InputAction for this player.
    /// </summary>
    public override InputMappingProfile? CurrentProfile => _currentProfile;

    /// <summary>
    /// This is the public method for configuring the input source on-the-fly.
    /// </summary>
    /// <param name="profile">The controls to read from now on.</param>
    /// <param name="ignorePressThisFrame">
    /// Ask for this when the button just pressed is what gave somebody this body: presses and releases made in this frame
    /// are then not reported. A source that is not ready yet holds them back in its ready frame without being asked.
    /// </param>
    public void ApplyMappingProfile(InputMappingProfile profile, bool ignorePressThisFrame = false)
    {
        if (profile == null)
        {
            JmoLogger.Error(this, "Attempted to apply a null InputMappingProfile.");
            return;
        }
        if (ignorePressThisFrame && IsNodeReady()) { _givenControlsInFrame = Engine.GetProcessFrames(); }
        bool changed = !ReferenceEquals(_currentProfile, profile);
        _currentProfile = profile;
        _actionBindings = profile.ActionBindings;
        _vectorBindings = profile.VectorBindings;
        if (!changed) { return; }
        // What the old profile buffered may name actions the new one never polls, so nothing would clear it.
        ClearIntents();
        RaiseProfileChanged(profile);
    }

    private void ClearIntents()
    {
        _processIntents.Clear();
        _physicsIntents.Clear();
        _physicsBuffer.Clear();
    }

    public override void _Ready()
    {
        base._Ready();
        if (Engine.IsEditorHint()) { return; }
        _owner = GetOwnerOrNull<Node>();

        // Auto-apply inspector profile if set (otherwise caller must use ApplyMappingProfile)
        if (_inputProfile != null)
        {
            ApplyMappingProfile(_inputProfile);
        }
        else if (_actionBindings.Count == 0 && _vectorBindings.Count == 0)
        {
            JmoLogger.Warning(this, "No InputMappingProfile assigned and no bindings configured. Call ApplyMappingProfile() before use.");
        }

        // Pre-size dictionaries to avoid rehash allocations during first frames
        int capacity = _actionBindings.Count + _vectorBindings.Count;
        _processIntents = new Dictionary<InputAction, IntentData>(capacity);
        _physicsIntents = new Dictionary<InputAction, IntentData>(capacity);
        _givenControlsInFrame = Engine.GetProcessFrames();

        if (!IsActive) { return; }
        ProcessFrameUpdateIntentStates();
        PhysicsFramePublishBuffer();
    }

    /// <summary>
    ///     Returns a snapshot of the intents captured during the last _Process frame.
    ///     This method is safe to call from _Process.
    /// </summary>
    /// <remarks>Ideal for UI.</remarks>
    public override IReadOnlyDictionary<InputAction, IntentData> GetProcessIntents()
    {
        return _processIntents;
    }
    /// <summary>
    ///     Returns a snapshot of the intents captured during the last _PhysicsProcess frame.
    ///     This method is safe to call from _PhysicsProcess.
    /// </summary>
    /// <remarks>Ideal for physics inputs.</remarks>
    public override IReadOnlyDictionary<InputAction, IntentData> GetPhysicsIntents()
    {
        return _physicsIntents;
    }

    public override T GetIntent<T>(InputAction inputAction)
    {
        if (!_processIntents.TryGetValue(inputAction, out var intentData))
        {
            throw JmoLogger.LogAndRethrow(
                new System.Collections.Generic.KeyNotFoundException(
                    $"InputAction '{inputAction.ActionName}' not found in process intents."),
                this);
        }

        var value = intentData.GetValue();
        if (value is T typedValue)
        {
            return typedValue;
        }

        throw JmoLogger.LogAndRethrow(
            new System.InvalidCastException(
                $"Intent for '{inputAction.ActionName}' is {value?.GetType().Name ?? "null"}, not {typeof(T).Name}."),
            this);
    }

    /// <summary>
    ///     Reads the input again and publishes it to both snapshots now, ahead of the next frame. For a change no
    ///     frame has seen, such as actions let go while the tree is paused: without it the first physics tick after the
    ///     pause still reads them held. Does nothing while <see cref="IsActive"/> is false.
    /// </summary>
    public void Resample()
    {
        if (!IsActive) { return; }
        ProcessFrameUpdateIntentStates();
        PhysicsFramePublishBuffer();
    }

    /// <summary>
    ///     Input polling happens in _Process to ensure no inputs are missed.
    /// </summary>
    public override void _Process(double delta)
    {
        if (!IsActive)
        {
            return;
        }

        ProcessFrameUpdateIntentStates();
    }

    /// <summary>
    /// On the physics tick, this acts as the synchronization point.
    /// It "publishes" the collected inputs from the buffer to the public physics dictionary.
    /// </summary>
    public override void _PhysicsProcess(double delta)
    {
        if (!IsActive)
        {
            return;
        }

        PhysicsFramePublishBuffer();
    }

    // call with either process or physics
    private void ProcessFrameUpdateIntentStates()
    {
        // Always clear the process-specific dictionary for a fresh snapshot.
        _processIntents.Clear();

        // A press or release in the frame the source got its controls was made to get them: the button a player joins
        // or takes a body over with is not also their first action.
        var justGiven = _givenControlsInFrame == Engine.GetProcessFrames();

        // --- Poll and update the buffers ---
        // Process all boolean/pressed/released actions
        foreach (var binding in _actionBindings)
        {
            if (binding?.Action == null) { continue; }

            bool isJustPressed = !justGiven && Input.IsActionJustPressed(binding.GodotActionName);
            bool isPressed = Input.IsActionPressed(binding.GodotActionName);
            bool isJustReleased = !justGiven && Input.IsActionJustReleased(binding.GodotActionName);

            // 1. Populate the _processIntents dictionary for immediate UI feedback.
            var processResult = binding.PollType switch {
                InputActionPollType.JustPressed => isJustPressed,
                InputActionPollType.Pressed => isPressed,
                InputActionPollType.JustReleased => isJustReleased,
                _ => false
            };

            // add to map
            _processIntents[binding.Action] = new IntentData(processResult);

            // 2. Update the physics buffer.
            // For continuous states, always set the latest value.
            if (binding.PollType == InputActionPollType.Pressed)
            {
                _physicsBuffer[binding.Action] = new IntentData(isPressed);
            }
            // For one-shot events, only add them to the buffer if they occurred.
            else if (isJustPressed && binding.PollType == InputActionPollType.JustPressed)
            {
                _physicsBuffer[binding.Action] = new IntentData(true);
            }
            else if (isJustReleased && binding.PollType == InputActionPollType.JustReleased)
            {
                _physicsBuffer[binding.Action] = new IntentData(true);
            }
        }

        // A vector binding reads for a body, so a source that no scene owns reads none.
        if (_owner == null) { return; }

        foreach (var binding in _vectorBindings)
        {
            if (binding?.Action == null) { continue; }

            var moveVector = binding.GetVectorInput(_owner);
            // Vectors are continuous states, so update both dictionaries/buffers.
            // The binding's Semantic is stamped onto IntentData so downstream
            // consumers can distinguish directional (stick) from positional (mouse)
            // without magnitude-based heuristics.
            _processIntents[binding.Action] = new IntentData(moveVector, binding.Semantic);
            _physicsBuffer[binding.Action] = new IntentData(moveVector, binding.Semantic);
        }
    }

    private void PhysicsFramePublishBuffer()
    {
        // Step 1: Publish the buffer.
        // Overwrite the public dictionary with a copy of everything the buffer has collected.
        _physicsIntents.Clear();
        foreach (var intent in _physicsBuffer)
        {
            _physicsIntents[intent.Key] = intent.Value;
        }

        // Step 2: Clear transient events from the buffer.
        // We do this so "JustPressed" actions don't persist into the next physics frame.
        // Continuous actions like "Pressed" or vectors are left alone, as they will be
        // overwritten by the next _Process call anyway.
        _actionsToClear.Clear();
        foreach (var binding in _actionBindings)
        {
            if (binding?.Action == null) { continue; }
            if (binding.PollType == InputActionPollType.JustPressed || binding.PollType == InputActionPollType.JustReleased)
            {
                if (_physicsBuffer.ContainsKey(binding.Action))
                {
                    _actionsToClear.Add(binding.Action);
                }
            }
        }

        foreach (var action in _actionsToClear)
        {
            _physicsBuffer.Remove(action);
        }
    }
}
