using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using AwesomeAssertions;
using NUnit.Framework;
using Plotly.Blazor.LayoutLib;
using Plotly.Blazor.Traces;

namespace Plotly.Blazor.Tests;

/// <summary>Clone(), the partial updates of Relayout/Restyle and the payload preparation all rest on these helpers.</summary>
public class ExtensionsTests
{
    [Test]
    public void DeepClone_OfALayout_IsIndependentOfTheOriginal()
    {
        var original = new Layout { Width = 1, Title = new Title { Text = "a" }, Annotations = [new Annotation { Text = "n" }] };

        var clone = original.DeepClone();
        original.Title.Text = "b";
        original.Annotations[0].Text = "m";
        original.Annotations.Add(new Annotation());

        clone.Width.Should().Be(1);
        clone.Title.Text.Should().Be("a");
        clone.Annotations.Should().ContainSingle().Which.Text.Should().Be("n");
    }

    private class Base
    {
        private Node hidden;

        public Node Hidden { get => hidden; set => hidden = value; }
    }

    private sealed class Node : Base
    {
        public string Name;
        public Node Next;
        public Action Callback;
        public Node[,] Grid;
        public int[] Numbers;
    }

    [Test]
    public void Copy_KeepsCyclesAndSharedReferences_CopiesArraysAndBasePrivateFields_AndDropsDelegates()
    {
        var shared = new Node { Name = "shared" };
        var root = new Node { Name = "root", Callback = () => { }, Numbers = [1, 2], Grid = new Node[2, 2], Hidden = shared };
        root.Next = root;
        root.Grid[0, 0] = shared;
        root.Grid[1, 1] = shared;

        var copy = root.Copy();

        copy.Should().NotBeSameAs(root);
        copy.Next.Should().BeSameAs(copy, "a cycle stays a cycle in the copy");
        copy.Callback.Should().BeNull();
        copy.Numbers.Should().Equal(1, 2).And.NotBeSameAs(root.Numbers);
        copy.Grid[0, 0].Should().NotBeSameAs(shared).And.BeSameAs(copy.Grid[1, 1]);
        copy.Grid[0, 0].Name.Should().Be("shared");
        copy.Hidden.Should().BeSameAs(copy.Grid[0, 0], "the private field of the base class is copied too");
        ((object)null).Copy().Should().BeNull();
        "text".Copy().Should().Be("text");
        new Node[0, 0].Copy().Should().BeOfType<Node[,]>().Which.Length.Should().Be(0);
    }

    [Test]
    public void Populate_TakesTheSetValues_AndKeepsTheRest()
    {
        var layout = new Layout { Width = 1, Height = 2 };

        layout.Populate("{\"width\":3}").Should().BeSameAs(layout);

        (layout.Width, layout.Height).Should().Be((3m, 2m));
    }

    [Test]
    public void PrepareJsInterop_PassesSimpleValuesThrough_AndWritesObjectsWithoutNulls()
    {
        ((object)null).PrepareJsInterop().Should().BeNull();
        5.PrepareJsInterop().Should().Be(5);
        "s".PrepareJsInterop().Should().Be("s");

        var element = JsonDocument.Parse("{\"a\":1}").RootElement;
        element.PrepareJsInterop().Should().Be(element);

        JsonSerializer.Serialize(new { a = 1, b = (string)null }.PrepareJsInterop()).Should().Be("{\"a\":1}");
        JsonSerializer.Serialize(new Scatter { Name = "n" }.PrepareJsInterop(PlotlyJsInterop.SerializerOptions)).Should().Be("{\"type\":\"scatter\",\"name\":\"n\"}");
    }

    [Test]
    public void AddRange_And_InsertRange_WorkOnAnyList_AndRejectNull()
    {
        IList<int> list = [1, 4];
        list.InsertRange(1, [2, 3]);
        list.AddRange([5]);
        list.Should().Equal(1, 2, 3, 4, 5);

        IList<int> collection = new Collection<int> { 1 };
        collection.AddRange([2, 3]);
        collection.Should().Equal(1, 2, 3);

        FluentActions.Invoking(() => ((IList<int>)null).AddRange([1])).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => list.AddRange(null)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => ((IList<int>)null).InsertRange(0, [1])).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => list.InsertRange(0, null)).Should().Throw<ArgumentNullException>();
    }

    [Test]
    public void ActiveOptimizations_DescribeWhatTheWireFormatVariantSays()
    {
        var all = ActiveOptimizations.All;

        ActiveOptimizations.Describe().Should().Be(all.Count == 0 ? "none (baseline)" : string.Join(", ", all));
        all.Contains("OPT5_BINARY_DATA").Should().Be(ActiveOptimizations.WireFormatVariant == "opt5");
        all.Contains("OPT3_JSON_ELEMENT_PASSTHROUGH").Should().Be(ActiveOptimizations.WireFormatVariant != "baseline");
    }
}
