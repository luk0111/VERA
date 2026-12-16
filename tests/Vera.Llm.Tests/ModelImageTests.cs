using SkiaSharp;

using Vera.Core;
using Vera.Vision;
using Vera.Vision.Frames;

namespace Vera.Llm.Tests;

public sealed class ModelImageTests
{
    private static readonly UiElement Window = new(0, "Window", "App", new ScreenRect(100, 100, 800, 600), true, "window");
    private static readonly UiElement Button = new(1, "Button", "OK", new ScreenRect(300, 300, 100, 40), true, "ok");

    [Fact]
    public void Vision_elements_are_drawn_as_model_boundaries()
    {
        var found = Button with { Source = ElementSource.Vision };

        var image = ModelImage.Build(Screen(800, 600, Window, found), ImagePipeline.Default);

        ModelImage.ToDraft(image, FrameSources.Model, "App").BoundariesOrigin.ShouldBe(BoundaryOrigins.Model);
        ModelImage.ToDraft(ModelImage.Build(Screen(800, 600, Window, Button), ImagePipeline.Default), FrameSources.Model, "App")
            .BoundariesOrigin.ShouldBe(BoundaryOrigins.UiTree);
    }

    [Fact]
    public void Text_lines_do_not_make_the_systems_elements_model_boundaries()
    {
        var text = new UiElement(2, TextLines.Role, "Saved", new ScreenRect(300, 400, 100, 20), true, "Text:Saved", Source: ElementSource.Vision);

        ModelImage.Build(Screen(800, 600, Window, Button, text), ImagePipeline.Default).BoundariesOrigin.ShouldBe(BoundaryOrigins.UiTree);
    }

    [Fact]
    public void A_small_image_keeps_its_size()
    {
        var image = ModelImage.Build(Screen(800, 600, Window, Button), ImagePipeline.Default);

        using var sent = SKBitmap.Decode(image.SentPng);
        (sent.Width, sent.Height).ShouldBe((800, 600));
    }

    [Fact]
    public void A_wide_image_is_scaled_to_1280()
    {
        var window = Window with { Bounds = new ScreenRect(0, 0, 2560, 1440) };

        var image = ModelImage.Build(Screen(2560, 1440, window, Button), ImagePipeline.Default);

        using var sent = SKBitmap.Decode(image.SentPng);
        (sent.Width, sent.Height).ShouldBe((1280, 720));
    }

    [Fact]
    public void The_mark_lands_on_the_element_after_a_resize()
    {
        var window = Window with { Bounds = new ScreenRect(0, 0, 2560, 1440) };
        var button = Button with { Bounds = new ScreenRect(600, 600, 200, 80) };

        var image = ModelImage.Build(Screen(2560, 1440, window, button), ImagePipeline.Default);

        using var sent = SKBitmap.Decode(image.SentPng);
        sent.GetPixel(300, 300).ShouldNotBe(SKColors.White);
        sent.GetPixel(200, 200).ShouldBe(SKColors.White);
        image.Boundaries.ShouldHaveSingleItem().ShouldBe(new FrameBoundary(1, "Button", "OK", new ScreenRect(300, 300, 100, 40)));
    }

    [Fact]
    public void Boundaries_are_relative_to_the_window()
    {
        var image = ModelImage.Build(Screen(800, 600, Window, Button), ImagePipeline.Default);

        image.Boundaries.ShouldHaveSingleItem().Rect.ShouldBe(new ScreenRect(200, 200, 100, 40));
    }

    [Fact]
    public void The_default_chain_draws_the_same_marks_as_before()
    {
        var screen = Screen(800, 600, Window, Button);

        ModelImage.Build(screen, ImagePipeline.Default).SentPng.ShouldBe(SetOfMarks.Draw(screen.ScreenshotPng, screen.Elements));
    }

    [Fact]
    public void Stages_end_with_the_marked_image_in_the_draft()
    {
        var image = ModelImage.Build(Screen(800, 600, Window, Button), ImagePipeline.Default);

        var draft = ModelImage.ToDraft(image, FrameSources.Preview, "App");

        draft.Stages.Select(s => s.Name).ShouldBe(["original", "Resize"]);
        draft.SentPng.ShouldBe(image.SentPng);
        draft.Source.ShouldBe("preview");
        draft.BoundariesOrigin.ShouldBe("uiTree");
    }

    [Fact]
    public void A_list_without_the_window_first_is_rejected() =>
        Should.Throw<ArgumentException>(() => ModelImage.Build(Screen(800, 600, Button), ImagePipeline.Default));

    private static ScreenState Screen(int width, int height, params UiElement[] elements) =>
        new("App", elements, SetOfMarksTests.WhitePng(width, height), []);
}
