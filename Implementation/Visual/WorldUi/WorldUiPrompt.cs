namespace Jmodot.Implementation.Visual.WorldUi;

using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Jmodot.Core.Visual.Effects;
using Jmodot.Implementation.Components;
using Jmodot.Implementation.Shared;
using Jmodot.Implementation.Visual;
using GCol = Godot.Collections;

/// <summary>
/// Places world-space UI around its host's MEASURED art: the <see cref="Above"/> elements stack
/// upward from the art's top, the <see cref="Below"/> elements downward from its bottom, each
/// separated by the style's <see cref="WorldUiStyle.AnchorPadding"/> in screen space. The host is the parent; the elements are
/// this node's direct children. Positions are automatic, so no element transform is authored.
/// </summary>
/// <remarks>
/// <para>
/// The prompt owns position, and hands its elements one look: its <see cref="Style"/> and the depth mode
/// <see cref="Depth"/> resolves to. It follows the style while in the tree, so a field edited on it shows at once. Each
/// <see cref="IWorldUiElement"/> owns how it renders and raises <see cref="IWorldUiElement.LayoutChanged"/> when its
/// size can change; the prompt then lays out once, in its own <c>_Process</c>, however many changes arrived that frame.
/// It also re-lays out when an element's visibility or the camera's pitch changes. A hidden element, or one that draws
/// nothing, takes no room in its stack. Callers never order a "set, then refresh" pair.
/// </para>
/// <para>
/// The prompt is exempt from the host's effects (<see cref="IVisualEffectExempt"/>), and fades with a host that fades
/// out (<see cref="IHostFadeParticipant"/>).
/// </para>
/// <para>
/// The prompt follows a stack when it is assigned and when its own children change, so an element listed
/// before it is parented is picked up when it is parented, with its <see cref="IWorldUiElement.LayoutChanged"/>.
/// The getters return copies, so an in-place edit changes nothing: assign a new array.
/// </para>
/// <para>
/// A prompt that is not visible in the tree (hidden itself, or under a hidden host) does not process. It
/// lays out on its first visible frame, since whatever changed while it was hidden was never laid out.
/// </para>
/// <para>
/// Host art is measured on the first frame after the prompt enters the tree, so a prompt moved to a
/// new parent brackets the new host. It is measured again on the frame after the host's
/// <see cref="EntitySizeController"/>, when the host has one as a direct child, changes its applied scale, and
/// after <see cref="Remeasure"/>, which a caller whose host art changes by any other route must call. Layout
/// writes this node's whole transform: an identity basis at the host origin, at the art's measured depth,
/// overwriting any authored transform.
/// </para>
/// <para>
/// Misconfiguration (no <c>Node3D</c> parent, a listed node that is not a direct child, a node listed
/// in both stacks) raises a configuration warning and one <c>Error</c> at <c>_Ready</c>. A listed
/// node that is not an <see cref="IWorldUiElement"/> is skipped with a warning, and an element child
/// that neither stack lists is never placed and is named in a warning. <c>[Tool]</c> so the warnings
/// reach the scene dock; no layout or runtime log runs in the editor.
/// </para>
/// </remarks>
[GlobalClass, Tool]
public partial class WorldUiPrompt : Node3D, IHostFadeParticipant
{
    private GCol.Array<Node3D> _above = new();
    private GCol.Array<Node3D> _below = new();
    private readonly List<IWorldUiElement> _subscribed = new();

    private VisualBounds3D _bounds = VisualBounds3D.Unmeasured;
    private bool _measurePending = true;
    private bool _layoutPending = true;
    private float _appliedScreenUp = float.NaN;
    private bool _styleFaultsLogged;
    private bool _unmeasuredLogged;
    private bool _placementLogged;

    private WorldUiStyle? _style;
    private WorldUiStyle? _followedStyle;
    private WorldUiTransition? _transition;
    private WorldUiPromptDepth _depth;

    /// <summary>
    /// The look this prompt draws with. Null is a configuration warning, and the prompt draws with
    /// <see cref="WorldUiStyle.Fallback"/>. Setting it, or editing a field of it, applies it to every element child;
    /// a different transition takes over at once, with no motion.
    /// </summary>
    [Export]
    public WorldUiStyle? Style
    {
        get => _style;
        set
        {
            _style = value;
            FollowStyle(IsInsideTree() ? value : null);
            Restyle();
        }
    }

    /// <summary>
    /// How this prompt draws against the world: the style's depth mode, or an override, so one style serves both depths.
    /// </summary>
    [Export]
    public WorldUiPromptDepth Depth
    {
        get => _depth;
        set
        {
            _depth = value;
            Restyle();
        }
    }

    /// <summary>The depth mode the elements draw with: <see cref="Depth"/>, resolved against the style.</summary>
    public WorldUiDepthMode ResolvedDepth => _depth switch
    {
        WorldUiPromptDepth.SortedWithWorld => WorldUiDepthMode.SortedWithWorld,
        WorldUiPromptDepth.AlwaysOnTop => WorldUiDepthMode.AlwaysOnTop,
        _ => ResolvedStyle.DepthMode,
    };

    /// <summary>
    /// Gates that are closed from the start, so the prompt stays hidden until each has been opened. List a gate here
    /// when what drives it is not in the scene yet, or cannot close it before the first frame.
    /// </summary>
    [Export]
    public GCol.Array<StringName> GatesClosedAtStart
    {
        get => _gatesClosedAtStart.Duplicate();
        set
        {
            _gatesClosedAtStart = value ?? new GCol.Array<StringName>();
            UpdateConfigurationWarnings();
        }
    }

    private GCol.Array<StringName> _gatesClosedAtStart = new();
    private readonly Dictionary<StringName, bool> _gates = new();
    private readonly HashSet<StringName> _undrivenGates = new();
    private bool _undrivenGatesLogged;
    private bool _shown = true;
    private bool _motionSettled;
    private Tween? _tween;
    private float _presentationAlpha = 1f;
    private Vector3 _presentationOffset = Vector3.Zero;
    private float _presentationScale = 1f;
    private float _hostFadeAlpha = 1f;

    /// <summary>True while every gate in <see cref="GatesClosedAtStart"/> or set through <see cref="SetGate"/> is open; true with no gates.</summary>
    public bool IsShown => _shown;

    /// <summary>Raised with the new <see cref="IsShown"/> when a <see cref="SetGate"/> changes it, after the show or hide has begun.</summary>
    public event Action<bool> ShownChanged = delegate { };

    /// <summary>Alpha of every element, 0 to 1. Driven by a transition; a caller reads it and never needs to write it.</summary>
    public float PresentationAlpha
    {
        get => _presentationAlpha;
        set
        {
            _presentationAlpha = value;
            _layoutPending = true;
            ApplyPresentationAlpha();
        }
    }

    /// <summary>
    /// The host's own fade, 0 to 1, multiplied over <see cref="PresentationAlpha"/>, so a show or hide running during
    /// it never undoes it. Driven through <see cref="AddHostFadeTweener"/>; entering the tree resets it.
    /// </summary>
    public float HostFadeAlpha
    {
        get => _hostFadeAlpha;
        set
        {
            _hostFadeAlpha = value;
            ApplyPresentationAlpha();
        }
    }

    private float ElementAlpha => _presentationAlpha * _hostFadeAlpha;

    /// <inheritdoc/>
    public PropertyTweener AddHostFadeTweener(Tween tween, float targetAlpha, float duration)
        => tween.TweenProperty(this, nameof(HostFadeAlpha), targetAlpha, duration);

    /// <summary>Offset of every element from its laid-out position, in metres. Driven by a transition.</summary>
    public Vector3 PresentationOffset
    {
        get => _presentationOffset;
        set
        {
            _presentationOffset = value;
            _layoutPending = true;
        }
    }

    /// <summary>Uniform scale of every element. Driven by a transition.</summary>
    public float PresentationScale
    {
        get => _presentationScale;
        set
        {
            _presentationScale = value;
            _layoutPending = true;
        }
    }

    /// <summary>
    /// Opens or closes the named gate. The prompt is shown while every gate it knows is open, so any
    /// number of triggers share it, each owning its own name.
    /// </summary>
    /// <remarks>
    /// A call that leaves <see cref="IsShown"/> unchanged raises nothing and starts no motion. A change runs the
    /// style's <see cref="WorldUiStyle.Transition"/> from the current presentation channels, reversing one that is
    /// still running. It applies at once, with no motion, when there is no transition or it has no usable
    /// duration, and for a change made before the prompt has processed a visible frame, so a gate that starts
    /// closed never flashes the prompt. The motion plays as soon as the prompt has been hidden by such a change.
    /// </remarks>
    public void SetGate(StringName gate, bool open)
    {
        _gates[gate] = open;
        _undrivenGates.Remove(gate);
        bool shown = _gates.Values.All(isOpen => isOpen);
        if (open && !shown) { LogUndrivenGatesOnce(gate); }
        if (shown == _shown) { return; }

        _shown = shown;
        PlayShownChange(shown);
        ShownChanged(shown);
    }

    /// <summary>
    /// Names the gates a prompt still waits for that nothing has opened or closed since it started. A misspelt name in
    /// <see cref="GatesClosedAtStart"/> looks the same on screen as a driver that has not arrived yet.
    /// </summary>
    private void LogUndrivenGatesOnce(StringName opened)
    {
        if (_undrivenGatesLogged || _undrivenGates.Count == 0) { return; }

        _undrivenGatesLogged = true;
        JmoLogger.Info(this, $"[WorldUi] {Name}: gate '{opened}' opened, but the prompt stays hidden until these open too, "
            + $"and nothing has driven them yet: {string.Join(", ", _undrivenGates)}.");
    }

    private void PlayShownChange(bool shown, bool canAnimate = true)
    {
        _tween?.Kill();
        _tween = null;

        WorldUiTransition? transition = _style?.Transition;
        if (transition == null || !IsInsideTree())
        {
            ApplyRestState();
            Visible = shown;
            _motionSettled |= !shown;
            return;
        }

        bool animate = canAnimate && _motionSettled && transition.EffectiveDuration > 0f;
        _tween = CreateTween().SetParallel(true);
        if (shown)
        {
            Visible = true;
            transition.AddShowTweeners(_tween, this);
        }
        else
        {
            transition.AddHideTweeners(_tween, this);
        }

        _tween.Chain().TweenCallback(Callable.From(shown ? OnShowFinished : OnHideFinished));
        if (animate)
        {
#if TOOLS
            AnimatedTweensStartedForTest++;
#endif
            return;
        }

        _tween.CustomStep(SnapStepSeconds);
        _motionSettled |= !shown;
    }

    /// <summary>A step longer than any transition: finishes every tweener and the closing callback at once.</summary>
    private const double SnapStepSeconds = 1e6;

    private void OnShowFinished() => _tween = null;

    private void OnHideFinished()
    {
        _tween = null;
        Visible = false;
    }

    private void ApplyRestState()
    {
        PresentationAlpha = 1f;
        PresentationOffset = Vector3.Zero;
        PresentationScale = 1f;
    }

    private void ApplyPresentationAlpha()
    {
        foreach (IWorldUiElement element in _subscribed)
        {
            element.SetPresentationAlpha(ElementAlpha);
        }
    }

    private WorldUiStyle ResolvedStyle => _style ?? WorldUiStyle.Fallback;

    /// <summary>Elements stacked above the art, nearest first. Each must be a direct child and a world-UI element (label or row).</summary>
    [Export]
    public GCol.Array<Node3D> Above
    {
        get => _above.Duplicate();
        set => ReplaceStack(ref _above, value);
    }

    /// <summary>Elements stacked below the art, nearest first. Each must be a direct child and a world-UI element (label or row).</summary>
    [Export]
    public GCol.Array<Node3D> Below
    {
        get => _below.Duplicate();
        set => ReplaceStack(ref _below, value);
    }

    /// <summary>
    /// Another prompt on the same host that this one stands outside of: each stack starts past what that prompt draws on
    /// its side, so the two never overlap, and moves with it as its elements change. Null starts both stacks at the art.
    /// Ignored, with a configuration warning, on every prompt of a loop: one whose chain of Outside leads back to it.
    /// </summary>
    [Export]
    public WorldUiPrompt? Outside
    {
        get => _outside;
        set
        {
            _outside = value;
            if (IsInsideTree())
            {
                FollowInnerPrompt();
                // What this takes beside the art changed, so the prompts outside it move too.
                AnnounceRoomChange();
            }
            UpdateConfigurationWarnings();
        }
    }

    private WorldUiPrompt? _outside;

    /// <summary>Raised when the room this prompt takes beside the art may have changed.</summary>
    private event Action RoomChanged = delegate { };
    private bool _announcingRoom;

    /// <summary>Scratch for <see cref="OutsideLeadsBack"/>, kept so a layout during a fade allocates nothing.</summary>
    private static readonly HashSet<WorldUiPrompt> Walked = new();

    // Prompts in a loop follow each other's changes, so the second visit of one announcement stops here.
    private void AnnounceRoomChange()
    {
        if (_announcingRoom) { return; }

        _announcingRoom = true;
        try { RoomChanged(); }
        finally { _announcingRoom = false; }
    }

    /// <summary>Whether following <see cref="Outside"/> from this prompt returns to it.</summary>
    private bool OutsideLeadsBack()
    {
        Walked.Clear();
        bool back = false;
        for (WorldUiPrompt? next = _outside; !back && next != null && IsInstanceValid(next) && Walked.Add(next); next = next._outside)
        {
            back = next == this;
        }

        Walked.Clear();
        return back;
    }

    /// <summary>
    /// Re-reads the host's art bounds and lays out on the next frame. Call it when the host's art changes by a
    /// route other than its <see cref="EntitySizeController"/>, which the prompt follows itself.
    /// </summary>
    public void Remeasure()
    {
        _measurePending = false;
        Node3D? host = ResolveHost();
        _bounds = host != null && host.IsInsideTree()
            ? EntityVisualBounds3D.Measure(host, extent: ArtExtent.DrawnPixels)
            : VisualBounds3D.Unmeasured;
        _layoutPending = true;
    }

    /// <summary>The node whose art is bracketed: the parent, when it is a <c>Node3D</c>.</summary>
    private Node3D? ResolveHost() => GetParent() as Node3D;

    public override void _EnterTree()
    {
        FollowStyle(_style);
        if (Engine.IsEditorHint()) { return; }

        _measurePending = true;
        _layoutPending = true;
        _placementLogged = false;
        _hostFadeAlpha = 1f;
        ReconcileSubscriptions();
        FollowHostSize();
        FollowInnerPrompt();
        FollowVisibility();
        // A transition changed while the prompt was out of the tree, where nothing was followed.
        if (IsNodeReady()) { AdoptTransition(); }
    }

    public override void _ExitTree()
    {
        FollowStyle(null);
        if (Engine.IsEditorHint()) { return; }

        Unsubscribe();
    }

    public override void _Ready()
    {
        // The Style setter runs while the scene loads, before the element children exist, so the
        // editor preview and the game both take the style here.
        ApplyStyleToElements();
        if (Engine.IsEditorHint()) { return; }

        foreach (StringName gate in _gatesClosedAtStart)
        {
            if (_gates.ContainsKey(gate)) { continue; }
            SetGate(gate, false);
            _undrivenGates.Add(gate);
        }

        FollowVisibility();
        LogStyleFaultsOnce();
        List<string> errors = Faults(includeWarningOnlyFaults: false);
        if (errors.Count > 0)
        {
            JmoLogger.Error(this, $"[WorldUi] {Name}: {string.Join(" ", errors)}");
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationChildOrderChanged)
        {
            UpdateConfigurationWarnings();
            ReconcileSubscriptions();
        }
        else if (what == NotificationVisibilityChanged)
        {
            FollowVisibility();
        }
    }

    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint()) { return; }

        _motionSettled = true;
        if (_measurePending) { Remeasure(); }

        float screenUp = CurrentScreenUp();
        if (!_layoutPending && Mathf.IsEqualApprox(screenUp, _appliedScreenUp)) { return; }

        LayOut(screenUp);
    }

    public override string[] _GetConfigurationWarnings() => Faults(includeWarningOnlyFaults: true).ToArray();

    private void ReplaceStack(ref GCol.Array<Node3D> stack, GCol.Array<Node3D>? value)
    {
        stack = value ?? new GCol.Array<Node3D>();
        _layoutPending = true;
        UpdateConfigurationWarnings();
        ReconcileSubscriptions();
    }

    /// <summary>
    /// Processes only while visible in the tree; becoming visible lays out on the next frame, since a
    /// hidden prompt laid out nothing that changed meanwhile.
    /// </summary>
    private void FollowVisibility()
    {
        if (Engine.IsEditorHint() || !IsInsideTree()) { return; }

        bool visible = IsVisibleInTree();
        if (visible)
        {
            _layoutPending = true;
        }

        SetProcess(visible);
        AnnounceRoomChange();
    }

    private void FollowInnerPrompt()
    {
        if (Engine.IsEditorHint()) { return; }

        this.RebindWhileInTree<WorldUiPrompt, Action>(_outside, OnElementLayoutChanged,
            static (source, handler) => source.RoomChanged += handler,
            static (source, handler) => source.RoomChanged -= handler);
        _layoutPending = true;
    }

    /// <summary>The screen height this prompt fills on one side of the art, each element with its padding, the prompt it
    /// stands outside of included. Nothing while hidden.</summary>
    private float RoomTaken(bool above)
    {
        if (!Visible) { return 0f; }

        float padding = ResolvedStyle.AnchorPadding;
        float own = (above ? PlaceableAbove() : PlaceableBelow()).Select(HeightInStack).Where(height => height > 0f)
            .Sum(height => height + padding);
        return own + InnerRoom(above);
    }

    private float InnerRoom(bool above)
        => _outside != null && IsInstanceValid(_outside) && !OutsideLeadsBack() ? _outside.RoomTaken(above) : 0f;

    /// <summary>
    /// Subscribes to exactly the elements the prompt places now. Runs when a stack is assigned, when this
    /// node's children change and on entering the tree, which together cover every way the placeable set
    /// can change except an in-place array edit.
    /// </summary>
    private void ReconcileSubscriptions()
    {
        if (Engine.IsEditorHint() || !IsInsideTree()) { return; }

        List<IWorldUiElement> placeable = PlaceableAbove().Concat(PlaceableBelow()).Select(pair => pair.Element).ToList();
        if (placeable.Count == _subscribed.Count && placeable.Zip(_subscribed).All(pair => ReferenceEquals(pair.First, pair.Second)))
        {
            return;
        }

        List<IWorldUiElement> joined = placeable.Where(element => !_subscribed.Contains(element)).ToList();
        Unsubscribe();
        foreach (IWorldUiElement element in placeable)
        {
            element.LayoutChanged += OnElementLayoutChanged;
            ((Node3D)element).VisibilityChanged += OnElementLayoutChanged;
            _subscribed.Add(element);
        }

        if (IsNodeReady())
        {
            foreach (IWorldUiElement element in joined)
            {
                element.ApplyStyle(ResolvedStyle, ResolvedDepth);
            }
        }

        _layoutPending = true;
    }

    private void Unsubscribe()
    {
        foreach (IWorldUiElement element in _subscribed)
        {
            element.LayoutChanged -= OnElementLayoutChanged;
            if (element is Node3D node && IsInstanceValid(node))
            {
                node.VisibilityChanged -= OnElementLayoutChanged;
            }
        }

        _subscribed.Clear();
    }

    private void OnElementLayoutChanged()
    {
        _layoutPending = true;
        AnnounceRoomChange();
    }

    /// <summary>
    /// The one path for a change of look: a style assigned, a field of it edited, or a depth chosen.
    /// </summary>
    private void Restyle()
    {
        ApplyStyleToElements();
        AdoptTransition();
        _layoutPending = true;
        AnnounceRoomChange();
        UpdateConfigurationWarnings();
    }

    /// <summary>
    /// Hands over to the style's transition with no motion. Each transition restores only the channels it drives, so
    /// the old one's are reset first and the new one's hidden state is applied to a prompt that is hidden.
    /// </summary>
    private void AdoptTransition()
    {
        if (ReferenceEquals(_style?.Transition, _transition)) { return; }

        _transition = _style?.Transition;
        if (_gates.Count == 0) { return; }

        ApplyRestState();
        PlayShownChange(_shown, canAnimate: false);
    }

    /// <summary>Listens for edits to <paramref name="style"/> and to no other; null listens to none.</summary>
    private void FollowStyle(WorldUiStyle? style)
    {
        ResourceExts.SetForwardedSlot(ref _followedStyle, style, new Callable(this, MethodName.Restyle));
    }

    private void ApplyStyleToElements()
    {
        WorldUiStyle style = ResolvedStyle;
        foreach (IWorldUiElement element in GetChildren().OfType<IWorldUiElement>())
        {
            element.ApplyStyle(style, ResolvedDepth);
        }
    }

    private void LogStyleFaultsOnce()
    {
        if (_styleFaultsLogged || Engine.IsEditorHint()) { return; }

        List<string> faults = StyleFaults().ToList();
        if (faults.Count == 0) { return; }

        _styleFaultsLogged = true;
        JmoLogger.Warning(this, $"[WorldUi] {Name}: {string.Join(" ", faults)}");
    }

    private IEnumerable<string> StyleFaults()
    {
        if (_style == null)
        {
            yield return "No Style is set, so the prompt draws with the framework fallback style.";
            yield break;
        }

        foreach (string fault in _style.Faults())
        {
            yield return fault;
        }

        if (_style.Transition != null)
        {
            foreach (string fault in _style.Transition.Faults())
            {
                yield return fault;
            }
        }
    }

    private void FollowHostSize()
    {
        EntitySizeController? size = null;
        ResolveHost()?.TryGetFirstChildOfType(out size);
        this.RebindWhileInTree<EntitySizeController, Action<float>>(size, OnHostScaleChanged,
            static (source, handler) => source.AppliedScaleChanged += handler,
            static (source, handler) => source.AppliedScaleChanged -= handler);
    }

    private void OnHostScaleChanged(float _) => _measurePending = true;

    private IEnumerable<(Node3D Node, IWorldUiElement Element)> PlaceableAbove() => Placeable(_above, exclude: null);

    /// <summary>An entry listed in both stacks is placed in Above only.</summary>
    private IEnumerable<(Node3D Node, IWorldUiElement Element)> PlaceableBelow() => Placeable(_below, exclude: _above);

    /// <summary>
    /// The one placeable filter, shared by subscription and layout: valid world-UI elements that are direct
    /// children, minus any already in <paramref name="exclude"/>.
    /// </summary>
    private IEnumerable<(Node3D Node, IWorldUiElement Element)> Placeable(GCol.Array<Node3D> stack, GCol.Array<Node3D>? exclude)
    {
        foreach (Node3D node in stack)
        {
            if (node != null && IsInstanceValid(node) && node.GetParent() == this && node is IWorldUiElement element
                && (exclude == null || !exclude.Contains(node)))
            {
                yield return (node, element);
            }
        }
    }

    private float CurrentScreenUp()
    {
        Camera3D? camera = GetViewport()?.GetCamera3D();
        return camera == null ? 1f : WorldUiLayout.ScreenUpFactor(camera.GlobalBasis.Y.Y);
    }

    private void LayOut(float screenUp)
    {
        _layoutPending = false;
        _appliedScreenUp = screenUp;
#if TOOLS
        LayoutCountForTest++;
#endif

        bool measured = _bounds.IsMeasured;
        if (!measured && !_unmeasuredLogged)
        {
            _unmeasuredLogged = true;
            JmoLogger.Warning(this, $"[WorldUi] {Name}: the host has no measurable art, so the prompt brackets the host origin.");
        }

        float centreY = measured ? _bounds.Center.Y + (_bounds.TrimShift.Y * ((1f / screenUp) - 1f)) : 0f;
        float halfHeight = measured ? _bounds.Size.Y * 0.5f : 0f;
        float centreX = measured ? _bounds.Center.X : 0f;
        float padding = ResolvedStyle.AnchorPadding;

        Transform = new Transform3D(Basis.Identity, new Vector3(0f, 0f, _bounds.Center.Z));
        Place(PlaceableAbove(), centreX, centreY, halfHeight + InnerRoom(above: true), padding, screenUp, 1);
        Place(PlaceableBelow(), centreX, centreY, halfHeight + InnerRoom(above: false), padding, screenUp, -1);
        if (ResolvedDepth == WorldUiDepthMode.SortedWithWorld)
        {
            LiftAboveHostGround(PlaceableAbove().Concat(PlaceableBelow()), padding);
        }

        foreach ((Node3D node, IWorldUiElement element) in PlaceableAbove().Concat(PlaceableBelow()))
        {
            node.Position += _presentationOffset;
            node.Scale = Vector3.One * _presentationScale;
            element.SetPresentationAlpha(ElementAlpha);
        }

        if (!_placementLogged)
        {
            _placementLogged = true;
            JmoLogger.Info(this, $"[WorldUi] {Name}: placed {PlaceableAbove().Count()} above and {PlaceableBelow().Count()} below " +
                $"{GetParent()?.Name} art {_bounds.Size.Y:F2} m tall, padding {padding:F2} m, screen-up {screenUp:F3}.");
        }
    }

    private static void Place(
        IEnumerable<(Node3D Node, IWorldUiElement Element)> stack, float centreX, float centreY, float halfHeight, float padding,
        float screenUp, int direction)
    {
        List<(Node3D Node, IWorldUiElement Element)> elements = stack.ToList();
        float[] centres = WorldUiLayout.StackCentres(
            centreY, halfHeight, padding, screenUp, elements.Select(HeightInStack).ToArray(), direction);

        for (int i = 0; i < elements.Count; i++)
        {
            elements[i].Node.Position = new Vector3(centreX, centres[i], 0f);
        }
    }

    /// <summary>The room an element takes in its stack: none while hidden.</summary>
    private static float HeightInStack((Node3D Node, IWorldUiElement Element) entry)
        => entry.Node.Visible ? entry.Element.RenderedHeight : 0f;

    /// <summary>
    /// Keeps a depth-tested element out of the ground it would otherwise sink into. The stacks grow along
    /// world Y at the art's depth, so under a pitched camera a below-art element lands under the host's
    /// ground and the ground would hide it. An element whose drawn bottom edge falls under the host origin
    /// plus <paramref name="padding"/> moves along the camera's view axis toward the camera until it clears;
    /// an orthographic camera draws it at the same screen position. A perspective camera is left unlifted,
    /// since moving toward it would change the element's drawn size.
    /// </summary>
    private void LiftAboveHostGround(IEnumerable<(Node3D Node, IWorldUiElement Element)> elements, float padding)
    {
        Camera3D? camera = GetViewport()?.GetCamera3D();
        if (camera == null || camera.Projection != Camera3D.ProjectionType.Orthogonal) { return; }

        Basis toLocal = GlobalBasis.Inverse();
        Vector3 back = (toLocal * camera.GlobalBasis.Z).Normalized();
        Vector3 up = (toLocal * camera.GlobalBasis.Y).Normalized();
        if (!(back.Y > 0.01f)) { return; }

        foreach ((Node3D node, IWorldUiElement element) in elements)
        {
            float requiredCentreY = padding + (Mathf.Max(up.Y, 0f) * element.RenderedHeight * 0.5f);
            float shortfall = requiredCentreY - node.Position.Y;
            if (!(shortfall > 0f)) { continue; }

            node.Position += back * (shortfall / back.Y);
        }
    }

    /// <summary>
    /// The dock warning for a world-UI element child that neither stack lists. A subtype that derives its
    /// stacks itself overrides it to name what the designer can act on.
    /// </summary>
    protected virtual string UnplacedElementFault(Node element)
        => $"'{element.Name}' is a world-UI element that neither Above nor Below lists; it is never placed.";

    /// <summary>
    /// Configuration faults. Errors (no host, an entry that is not a direct child, an entry in both
    /// stacks) always; with <paramref name="includeWarningOnlyFaults"/>, also the skipped non-elements and
    /// the padding sentinel. Type tests here are editor-safe because every element type is [Tool].
    /// </summary>
    private List<string> Faults(bool includeWarningOnlyFaults)
    {
        var faults = new List<string>();
        if (ResolveHost() == null)
        {
            faults.Add("The parent is not a Node3D, so there is no host art to place around.");
        }

        foreach ((GCol.Array<Node3D> stack, string stackName) in new[] { (_above, "Above"), (_below, "Below") })
        {
            foreach (Node3D node in stack)
            {
                if (node == null || !IsInstanceValid(node))
                {
                    if (includeWarningOnlyFaults) { faults.Add($"{stackName} has an empty slot."); }
                    continue;
                }

                if (node.GetParent() != this)
                {
                    faults.Add($"{stackName} lists '{node.Name}', which is not a direct child of this prompt; it is not placed.");
                    continue;
                }

                if (includeWarningOnlyFaults && node is not IWorldUiElement)
                {
                    faults.Add($"{stackName} lists '{node.Name}', which is not a world-UI element (WorldUiLabel or WorldUiRow); it is skipped.");
                }
            }
        }

        if (OutsideLeadsBack())
        {
            faults.Add(_outside == this
                ? "Outside names this prompt itself, so it is ignored. Point it at the other prompt on this host."
                : $"Outside names '{_outside!.Name}', whose own Outside leads back here, so every prompt in that loop ignores "
                    + "its Outside and they draw over each other. Clear it on the one that sits nearest the art.");
        }

        if (_gatesClosedAtStart.Any(gate => gate == null || gate.IsEmpty))
        {
            faults.Add("Gates Closed At Start has an empty entry. Nothing can open it, so the prompt never shows.");
        }

        foreach (Node3D node in _above.Where(n => n != null && IsInstanceValid(n) && _below.Contains(n)))
        {
            faults.Add($"'{node.Name}' is listed in both Above and Below; it is placed in Above only.");
        }

        if (includeWarningOnlyFaults)
        {
            foreach (Node child in GetChildren().Where(c => c is IWorldUiElement && c is Node3D n && !_above.Contains(n) && !_below.Contains(n)))
            {
                faults.Add(UnplacedElementFault(child));
            }
        }

        if (includeWarningOnlyFaults)
        {
            faults.AddRange(StyleFaults());
        }

        return faults;
    }

    #region Test Helpers
#if TOOLS
    internal int LayoutCountForTest { get; private set; }

    /// <summary>Counts the show and hide tweens that actually animate, so a test can tell a snap from a tween.</summary>
    internal int AnimatedTweensStartedForTest { get; private set; }
#endif
    #endregion
}
