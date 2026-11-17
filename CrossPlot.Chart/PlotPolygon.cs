using System.Collections.Generic;
using Avalonia.Media;

namespace CrossPlot.Chart;

/// <summary>Вершина полигона в координатах данных (тех же, что X и Y точек).</summary>
public readonly record struct Vertex(double X, double Y);

/// <summary>
/// Замкнутый полигон на графике: имя для сообщений и списка («A», «B» …), вершины по порядку обхода и цвет.
/// Последняя вершина соединяется с первой сама — повторять первую вершину в конце не нужно.
/// </summary>
public sealed record PlotPolygon(string Name, IReadOnlyList<Vertex> Vertices, Color Color);
