namespace RiegoWebService.Models
{
    public sealed class RiegoRegistro
    {
        public int id { get; set; }

        // Contraseña usada para iniciar el sistema
        public string contraseña { get; set; } = string.Empty;

        // Fecha y hora en que se inició el sistema
        public DateTime inicio { get; set; }

        // Motivo de inicio (ej. "tierra_seca", "detenido")
        public string Motivo { get; set; } = string.Empty;

        // Nivel de humedad (puede ser nulo si el motivo es "detenido")
        public int? Humedad { get; set; }

        // Distancia medida por el sensor ultrasónico (puede ser nulo)
        public int? Distancia { get; set; }

        // Fecha y hora en que se creó el registro
        public DateTime Creado { get; set; }
    }
}
