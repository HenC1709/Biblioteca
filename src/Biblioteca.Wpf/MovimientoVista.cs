using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BibliotecaV2.Wpf;

internal static class MovimientoVista
{
    public static void Entrar(FrameworkElement elemento, double desplazamiento = 7, double opacidadInicial = 0.55)
    {
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
            return;

        var duracion = TimeSpan.FromMilliseconds(180);
        var desplazamientoVisual = elemento.RenderTransform as TranslateTransform ?? new TranslateTransform();
        elemento.RenderTransform = desplazamientoVisual;
        elemento.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(opacidadInicial, 1, duracion)
        {
            FillBehavior = FillBehavior.Stop
        });
        desplazamientoVisual.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(desplazamiento, 0, duracion)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }
}
