# 🌱 Sistema de Riego Automático

Proyecto académico y práctico que simula un **sistema de riego inteligente** controlado por sensores y validado mediante una clave de acceso.  
El sistema combina hardware (Arduino, sensores, LEDs, bomba de agua) con una aplicación de escritorio para monitoreo y control.

---

## 🚀 Funcionalidades principales

- **Validación de acceso**  
  - Ingreso de una clave de 3 dígitos desde un teclado matricial.  
  - Solo si la clave es correcta, se habilita el sistema de riego.

- **Sensores integrados**  
  - **Sensor de humedad**: activa el riego si el nivel está por debajo de un umbral definido.  
  - **Sensor ultrasónico**: activa el riego si detecta movimiento u objetos a una distancia establecida.

- **Indicadores visuales**  
  - LED **verde**: encendido cuando el sistema está regando.  
  - LED **rojo**: encendido cuando el sistema está detenido.

- **Control automático y manual**  
  - Activación y detención automática según las lecturas de los sensores.  
  - Control manual desde la aplicación de escritorio (iniciar, detener, reiniciar clave).

- **Registro en base de datos**  
  - Cada 5 segundos, mientras el sistema riega, se almacena:  
    - Hora de inicio del riego  
    - Nivel de humedad  
    - Método de activación (sensor de humedad o ultrasónico)  
    - Clave utilizada para habilitar el sistema  

---

## 🛠️ Tecnologías utilizadas

- **Arduino IDE**: programación del microcontrolador.  
- **Sensores**:  
  - Capacitivo de humedad V2.0  
  - Sensor ultrasónico HC-SR04  
- **Actuadores**: bomba de agua, LEDs indicadores.  
- **Aplicación de escritorio (WPF - C#)**: interfaz gráfica para monitoreo y control.  
- **Base de datos**: almacenamiento de registros de riego.  

---

## 📂 Estructura del proyecto

- `/Arduino/` → Código fuente para el microcontrolador.  
- `/DesktopApp/` → Aplicación WPF en C#.  
- `/Docs/` → Diagramas de bloques, documentación técnica.  
- `/Database/` → Scripts o configuración de la base de datos.  

---

## ⚙️ Instalación y uso

1. Clonar el repositorio:
   ```bash
   git clone https://github.com/<tu-usuario>/SistemaRiego.git
