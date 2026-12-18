namespace MaternityManagementSystem.Models;

public sealed record PatientArchiveAssessment(
    bool HasCurrentPregnancy,
    IReadOnlyList<Appointment> FutureAppointments);
