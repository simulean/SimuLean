using System;
using System.Collections.Generic;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A scene element whose engine type is several elements when the model is built
    /// (<see cref="SimuLean.Serialization.ICompositeHandler"/>): no engine element is its own (<see cref="SElement.GetElement"/>
    /// is null in a run), it is the view of its parts. <see cref="SceneModelBuilder"/> asks it for each part's view and gives it
    /// the parts once they are built.
    /// </summary>
    public interface ICompositeElement
    {
        /// <summary>The view of the part named <paramref name="partName"/>, asked while the model is built.</summary>
        IVElement PartView(string partName);

        /// <summary>The run's model is built: <paramref name="config"/> is the element's configuration in this run (an
        /// experiment may have changed it), <paramref name="part"/> gives the engine element of a part by its name.</summary>
        void BindParts(ElementConfig config, Func<string, Element> part);

        /// <summary>The part drawn by <paramref name="go"/>, an object under this one, or null (a click on it inspects it).</summary>
        Element PartAt(GameObject go);

        /// <summary>True when <paramref name="element"/> is one of its parts in this run.</summary>
        bool HasPart(Element element);

        /// <summary>Its parts in this run (none without a run): what holds its items.</summary>
        IEnumerable<Element> Parts { get; }

        /// <summary>The names of its parts, from its settings (edit time): expressions and metrics may name them.</summary>
        IEnumerable<string> PartNames();
    }
}
