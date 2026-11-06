namespace KrossPlot.Chart;

/// <summary>Точка кросс-плота: координаты X, Y и значение C (0…100), по которому выбирается её цвет.</summary>
public readonly record struct PlotPoint(double X, double Y, double C);
