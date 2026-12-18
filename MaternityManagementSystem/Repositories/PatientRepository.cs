
using Microsoft.EntityFrameworkCore;
using MaternityManagementSystem.Data;
using MaternityManagementSystem.Models;
using MaternityManagementSystem.Models.Reports;
using System.Text.Json;

namespace MaternityManagementSystem.Repositories;

public class PatientRepository
{
    private readonly IDbContextFactory<ClinicDbContext>? _contextFactory;

    public PatientRepository()
    {
    }

    public PatientRepository(
        IDbContextFactory<ClinicDbContext> contextFactory)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        _contextFactory = contextFactory;
    }

    private async Task<ClinicDbContext> CreateDbContextAsync(
        CancellationToken cancellationToken)
    {
        if (_contextFactory is not null)
        {
            return await _contextFactory.CreateDbContextAsync(
                cancellationToken);
        }

        return new ClinicDbContext();
    }

    public async Task<Patient> AddAsync(
        Patient patient,
        AuditLog auditLog,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(patient);
        ArgumentNullException.ThrowIfNull(auditLog);

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        await using var transaction =
            await dbContext.Database.BeginTransactionAsync(cancellationToken);

        dbContext.Patients.Add(patient);

        // Save first so the database generates the patient ID.
        await dbContext.SaveChangesAsync(cancellationToken);

        auditLog.EntityId = patient.Id;
        auditLog.OccurredAtUtc = DateTime.UtcNow;

        await dbContext.AuditLogs.AddAsync(
            auditLog,
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        // Commit both operations together.
        await transaction.CommitAsync(cancellationToken);

        return patient;
    }

    public async Task<Patient?> GetByIdAsync(
        int patientId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        return await dbContext.Patients
            .AsNoTracking()
            .FirstOrDefaultAsync(
                patient => patient.Id == patientId,
                cancellationToken);
    }

    public async Task<Patient?> GetByPatientNumberAsync(
        string patientNumber,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(patientNumber);

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        return await dbContext.Patients
            .AsNoTracking()
            .FirstOrDefaultAsync(
                patient => patient.PatientNumber == patientNumber,
                cancellationToken);
    }

    public async Task<List<Patient>> GetAllAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        return await dbContext.Patients
            .AsNoTracking()
            .Where(patient => !patient.IsArchived)
            .OrderBy(patient => patient.LastName)
            .ThenBy(patient => patient.FirstName)
            .ToListAsync(cancellationToken);
    }

    // Shared search logic used by all patient search methods.
    private static IQueryable<Patient> ApplySearchFilter(
        IQueryable<Patient> query,
        string? searchTerm)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return query;
        }

        string[] searchTerms = searchTerm
            .Trim()
            .ToLowerInvariant()
            .Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries);

        foreach (string term in searchTerms)
        {
            query = query.Where(patient =>
                patient.PatientNumber.ToLower().Contains(term) ||
                patient.FirstName.ToLower().Contains(term) ||
                (patient.MiddleName != null &&
                 patient.MiddleName.ToLower().Contains(term)) ||
                patient.LastName.ToLower().Contains(term) ||
                (patient.ContactNumber != null &&
                 patient.ContactNumber.Contains(term)));
        }

        return query;
    }

    public async Task<List<Patient>> SearchAsync(
        string searchTerm,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(searchTerm);

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        var query = dbContext.Patients
            .AsNoTracking()
            .Where(patient => !patient.IsArchived);

        query = ApplySearchFilter(query, searchTerm);

        return await query
            .OrderBy(patient => patient.LastName)
            .ThenBy(patient => patient.FirstName)
            .ThenBy(patient => patient.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<Patient>> SearchPageAsync(
        string searchTerm,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(searchTerm);

        if (pageNumber < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        }

        if (pageSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize));
        }

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        var query = dbContext.Patients
            .AsNoTracking()
            .Where(patient => !patient.IsArchived);

        query = ApplySearchFilter(query, searchTerm);

        return await query
            .OrderBy(patient => patient.LastName)
            .ThenBy(patient => patient.FirstName)
            .ThenBy(patient => patient.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountSearchResultsAsync(
        string searchTerm,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(searchTerm);

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        var query = dbContext.Patients
            .AsNoTracking()
            .Where(patient => !patient.IsArchived);

        query = ApplySearchFilter(query, searchTerm);

        return await query.CountAsync(cancellationToken);
    }

    public async Task<List<Patient>> SearchAllPatientsPageAsync(
        string searchTerm, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        ValidatePage(pageNumber, pageSize);
        await using var dbContext = await CreateDbContextAsync(cancellationToken);
        var query = ApplySearchFilter(dbContext.Patients.AsNoTracking(), searchTerm);
        return await query.OrderBy(patient => patient.LastName)
            .ThenBy(patient => patient.FirstName).ThenBy(patient => patient.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
    }

    public async Task<int> CountAllPatientSearchResultsAsync(
        string searchTerm, CancellationToken cancellationToken = default)
    {
        await using var dbContext = await CreateDbContextAsync(cancellationToken);
        return await ApplySearchFilter(dbContext.Patients.AsNoTracking(), searchTerm)
            .CountAsync(cancellationToken);
    }

    public async Task<List<Patient>> SearchArchivedPageAsync(
        string searchTerm,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ValidatePage(pageNumber, pageSize);
        await using var dbContext = await CreateDbContextAsync(cancellationToken);
        var query = ApplySearchFilter(
            dbContext.Patients.AsNoTracking().Where(patient => patient.IsArchived),
            searchTerm);
        return await query.OrderBy(patient => patient.LastName)
            .ThenBy(patient => patient.FirstName).ThenBy(patient => patient.Id)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountArchivedSearchResultsAsync(
        string searchTerm,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await CreateDbContextAsync(cancellationToken);
        var query = ApplySearchFilter(
            dbContext.Patients.AsNoTracking().Where(patient => patient.IsArchived),
            searchTerm);
        return await query.CountAsync(cancellationToken);
    }

    public async Task<PatientArchiveAssessment> GetArchiveAssessmentAsync(
        int patientId,
        DateTime clinicLocalNow,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await CreateDbContextAsync(cancellationToken);
        var patient = await dbContext.Patients.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == patientId, cancellationToken);
        if (patient is null)
            throw new KeyNotFoundException("We couldn't find this patient's record. Please refresh the list and try again.");

        bool currentPregnancy = await dbContext.Pregnancies.AsNoTracking()
            .AnyAsync(item => item.PatientId == patientId && item.Status == "Current", cancellationToken);
        DateOnly today = DateOnly.FromDateTime(clinicLocalNow);
        TimeOnly now = TimeOnly.FromDateTime(clinicLocalNow);
        var futureAppointments = await dbContext.Appointments.AsNoTracking()
            .Where(item => item.PatientId == patientId && !item.IsArchived &&
                (item.Status == "Scheduled" || item.Status == "Confirmed") &&
                (item.AppointmentDate > today ||
                    (item.AppointmentDate == today && item.StartTime > now)))
            .OrderBy(item => item.AppointmentDate).ThenBy(item => item.StartTime)
            .ToListAsync(cancellationToken);
        return new PatientArchiveAssessment(currentPregnancy, futureAppointments);
    }

    public async Task ArchiveAsync(
        int patientId,
        string reason,
        DateTime archivedAtUtc,
        DateTime clinicLocalNow,
        AuditLog auditLog,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await CreateDbContextAsync(cancellationToken);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var patient = await dbContext.Patients.FirstOrDefaultAsync(item => item.Id == patientId, cancellationToken)
            ?? throw new KeyNotFoundException("We couldn't find this patient's record. Please refresh the list and try again.");
        if (patient.IsArchived)
            throw new InvalidOperationException("This patient is already in Archived Patients.");
        bool currentPregnancy = await dbContext.Pregnancies.AnyAsync(
            item => item.PatientId == patientId && item.Status == "Current", cancellationToken);
        DateOnly today = DateOnly.FromDateTime(clinicLocalNow);
        TimeOnly now = TimeOnly.FromDateTime(clinicLocalNow);
        bool futureAppointment = await dbContext.Appointments.AnyAsync(item =>
            item.PatientId == patientId && !item.IsArchived &&
            (item.Status == "Scheduled" || item.Status == "Confirmed") &&
            (item.AppointmentDate > today || (item.AppointmentDate == today && item.StartTime > now)),
            cancellationToken);
        if (currentPregnancy)
            throw new InvalidOperationException("This patient still has an ongoing pregnancy. Please update the pregnancy record before archiving.");
        if (futureAppointment)
            throw new InvalidOperationException("This patient has upcoming appointments. Please reschedule or cancel these appointments before archiving.");
        patient.IsArchived = true;
        patient.ArchivedAtUtc = archivedAtUtc;
        patient.ArchiveReason = reason;
        patient.UpdatedAtUtc = archivedAtUtc;
        auditLog.EntityId = patient.Id;
        auditLog.OccurredAtUtc = archivedAtUtc;
        auditLog.Details = $"Patient ID {patient.Id}, number {patient.PatientNumber} archived. Reason: {reason}";
        dbContext.AuditLogs.Add(auditLog);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RestoreAsync(
        int patientId,
        DateTime restoredAtUtc,
        AuditLog auditLog,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await CreateDbContextAsync(cancellationToken);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var patient = await dbContext.Patients.FirstOrDefaultAsync(item => item.Id == patientId, cancellationToken)
            ?? throw new KeyNotFoundException("We couldn't find this patient's record. Please refresh the list and try again.");
        if (!patient.IsArchived)
            throw new InvalidOperationException("This patient is already in Active Patients.");
        patient.IsArchived = false;
        patient.ArchivedAtUtc = null;
        patient.ArchiveReason = null;
        patient.UpdatedAtUtc = restoredAtUtc;
        auditLog.EntityId = patient.Id;
        auditLog.OccurredAtUtc = restoredAtUtc;
        dbContext.AuditLogs.Add(auditLog);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static void ValidatePage(int pageNumber, int pageSize)
    {
        if (pageNumber < 1) throw new ArgumentOutOfRangeException(nameof(pageNumber));
        if (pageSize < 1) throw new ArgumentOutOfRangeException(nameof(pageSize));
    }

    public async Task<List<Patient>> GetPatientMasterListAsync(
        DateTime? startUtc = null,
        DateTime? endUtc = null,
        string? sex = null,
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        if (startUtc.HasValue &&
            endUtc.HasValue &&
            endUtc.Value <= startUtc.Value)
        {
            throw new ArgumentException(
                "The end date must be later than the start date.");
        }

        string? normalizedSex =
            string.IsNullOrWhiteSpace(sex) ? null : sex.Trim();

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        var query = dbContext.Patients
            .AsNoTracking();

        // Registration date filter.
        if (startUtc.HasValue)
        {
            query = query.Where(patient =>
                patient.CreatedAtUtc >= startUtc.Value);
        }

        if (endUtc.HasValue)
        {
            query = query.Where(patient =>
                patient.CreatedAtUtc < endUtc.Value);
        }

        // Sex filter.
        if (normalizedSex is not null)
        {
            query = query.Where(patient =>
                patient.Sex == normalizedSex);
        }

        // Shared patient search.
        query = ApplySearchFilter(query, searchTerm);

        return await query
            .OrderBy(patient => patient.LastName)
            .ThenBy(patient => patient.FirstName)
            .ThenBy(patient => patient.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task UpdateAsync(
        Patient patient,
        AuditLog auditLog,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(patient);
        ArgumentNullException.ThrowIfNull(auditLog);

        if (patient.Id <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(patient.Id));
        }

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        var existingPatient = await dbContext.Patients
            .FirstOrDefaultAsync(
                existing => existing.Id == patient.Id,
                cancellationToken);

        if (existingPatient is null)
        {
            throw new KeyNotFoundException(
                $"Patient with ID {patient.Id} was not found.");
        }

        // Capture existing editable values.
        var previousValues = new Dictionary<string, object?>
        {
            ["FirstName"] = existingPatient.FirstName,
            ["MiddleName"] = existingPatient.MiddleName,
            ["LastName"] = existingPatient.LastName,
            ["DateOfBirth"] = existingPatient.DateOfBirth,
            ["Sex"] = existingPatient.Sex,
            ["CivilStatus"] = existingPatient.CivilStatus,
            ["ContactNumber"] = existingPatient.ContactNumber,
            ["Email"] = existingPatient.Email,
            ["Address"] = existingPatient.Address,
            ["EmergencyContactName"] = existingPatient.EmergencyContactName,
            ["EmergencyContactNumber"] = existingPatient.EmergencyContactNumber
        };

        // Capture submitted editable values.
        var updatedValues = new Dictionary<string, object?>
        {
            ["FirstName"] = patient.FirstName,
            ["MiddleName"] = patient.MiddleName,
            ["LastName"] = patient.LastName,
            ["DateOfBirth"] = patient.DateOfBirth,
            ["Sex"] = patient.Sex,
            ["CivilStatus"] = patient.CivilStatus,
            ["ContactNumber"] = patient.ContactNumber,
            ["Email"] = patient.Email,
            ["Address"] = patient.Address,
            ["EmergencyContactName"] = patient.EmergencyContactName,
            ["EmergencyContactNumber"] = patient.EmergencyContactNumber
        };

        // Identify actual changes.
        var changedPreviousValues = new Dictionary<string, object?>();
        var changedNewValues = new Dictionary<string, object?>();

        foreach (var field in previousValues.Keys)
        {
            if (!Equals(previousValues[field], updatedValues[field]))
            {
                changedPreviousValues[field] = previousValues[field];
                changedNewValues[field] = updatedValues[field];
            }
        }

        // Nothing changed.
        if (changedPreviousValues.Count == 0)
        {
            return;
        }

        DateTime changedAtUtc = DateTime.UtcNow;

        // Update ONLY editable patient fields.
        existingPatient.FirstName = patient.FirstName;
        existingPatient.MiddleName = patient.MiddleName;
        existingPatient.LastName = patient.LastName;
        existingPatient.DateOfBirth = patient.DateOfBirth;
        existingPatient.Sex = patient.Sex;
        existingPatient.CivilStatus = patient.CivilStatus;
        existingPatient.ContactNumber = patient.ContactNumber;
        existingPatient.Email = patient.Email;
        existingPatient.Address = patient.Address;
        existingPatient.EmergencyContactName = patient.EmergencyContactName;
        existingPatient.EmergencyContactNumber = patient.EmergencyContactNumber;

        existingPatient.UpdatedAtUtc = changedAtUtc;

        // Prepare audit information.
        auditLog.EntityId = existingPatient.Id;
        auditLog.OccurredAtUtc = changedAtUtc;

        // Prepare record version.
        var recordVersion = new RecordVersion
        {
            EntityType = "Patient",
            EntityId = existingPatient.Id,

            PreviousValuesJson =
                JsonSerializer.Serialize(changedPreviousValues),

            NewValuesJson =
                JsonSerializer.Serialize(changedNewValues),

            StaffId = auditLog.StaffId,
            Username = auditLog.Username,
            ChangedAtUtc = changedAtUtc
        };

        await dbContext.AuditLogs.AddAsync(
            auditLog,
            cancellationToken);

        await dbContext.RecordVersions.AddAsync(
            recordVersion,
            cancellationToken);

        // Patient update, audit, and version history are saved together.
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<Patient> UpdateSmsReminderConsentAsync(
        int patientId,
        bool hasConsent,
        DateTime recordedAtUtc,
        int recordedByStaffId,
        AuditLog auditLog,
        CancellationToken cancellationToken = default)
    {
        if (patientId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(patientId));
        }

        if (recordedByStaffId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(recordedByStaffId));
        }

        ArgumentNullException.ThrowIfNull(auditLog);

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        var patient = await dbContext.Patients
            .FirstOrDefaultAsync(
                item => item.Id == patientId,
                cancellationToken);

        if (patient is null)
        {
            throw new KeyNotFoundException(
                $"Patient with ID {patientId} was not found.");
        }

        var previousValues = new Dictionary<string, object?>
        {
            [nameof(Patient.HasSmsReminderConsent)] =
                patient.HasSmsReminderConsent,
            [nameof(Patient.SmsReminderConsentGeneration)] =
                patient.SmsReminderConsentGeneration,
            [nameof(Patient.SmsReminderConsentRecordedAtUtc)] =
                patient.SmsReminderConsentRecordedAtUtc,
            [nameof(Patient.SmsReminderConsentRecordedByStaffId)] =
                patient.SmsReminderConsentRecordedByStaffId
        };

        if (patient.HasSmsReminderConsent != hasConsent)
        {
            patient.SmsReminderConsentGeneration =
                checked(patient.SmsReminderConsentGeneration + 1);
        }

        patient.HasSmsReminderConsent = hasConsent;
        patient.SmsReminderConsentRecordedAtUtc = recordedAtUtc;
        patient.SmsReminderConsentRecordedByStaffId = recordedByStaffId;
        patient.UpdatedAtUtc = recordedAtUtc;

        var newValues = new Dictionary<string, object?>
        {
            [nameof(Patient.HasSmsReminderConsent)] =
                patient.HasSmsReminderConsent,
            [nameof(Patient.SmsReminderConsentGeneration)] =
                patient.SmsReminderConsentGeneration,
            [nameof(Patient.SmsReminderConsentRecordedAtUtc)] =
                patient.SmsReminderConsentRecordedAtUtc,
            [nameof(Patient.SmsReminderConsentRecordedByStaffId)] =
                patient.SmsReminderConsentRecordedByStaffId
        };

        auditLog.EntityId = patient.Id;
        auditLog.OccurredAtUtc = recordedAtUtc;

        var recordVersion = new RecordVersion
        {
            EntityType = "Patient",
            EntityId = patient.Id,
            PreviousValuesJson = JsonSerializer.Serialize(previousValues),
            NewValuesJson = JsonSerializer.Serialize(newValues),
            StaffId = recordedByStaffId,
            Username = auditLog.Username,
            ChangedAtUtc = recordedAtUtc
        };

        dbContext.AuditLogs.Add(auditLog);
        dbContext.RecordVersions.Add(recordVersion);

        await dbContext.SaveChangesAsync(cancellationToken);

        return patient;
    }

    public async Task<IndividualPatientRecordReport?> GetIndividualPatientRecordReportAsync(
        int patientId,
        CancellationToken cancellationToken = default)
    {
        if (patientId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(patientId));
        }

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        // Retrieve the patient.
        var patient = await dbContext.Patients
            .AsNoTracking()
            .FirstOrDefaultAsync(
                p => p.Id == patientId,
                cancellationToken);

        if (patient is null)
        {
            return null;
        }

        // Retrieve all pregnancies belonging to the patient.
        var pregnancies = await dbContext.Pregnancies
            .AsNoTracking()
            .Where(p => p.PatientId == patientId)
            .OrderBy(p => p.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        var pregnancyIds = pregnancies
            .Select(p => p.Id)
            .ToList();

        // Retrieve prenatal visits belonging to those pregnancies.
        var prenatalVisits = await dbContext.PrenatalVisits
            .AsNoTracking()
            .Where(v => pregnancyIds.Contains(v.PregnancyId))
            .OrderBy(v => v.VisitDate)
            .ThenBy(v => v.Id)
            .ToListAsync(cancellationToken);

        var prenatalVisitIds = prenatalVisits
            .Select(v => v.Id)
            .ToList();

        // Retrieve non-archived vital signs.
        var vitalSigns = await dbContext.VitalSigns
            .AsNoTracking()
            .Where(v =>
                !v.IsArchived &&
                prenatalVisitIds.Contains(v.PrenatalVisitId))
            .OrderBy(v => v.RecordedAtUtc)
            .ThenBy(v => v.Id)
            .ToListAsync(cancellationToken);

        // Retrieve non-archived laboratory results.
        var laboratoryResults = await dbContext.LaboratoryResults
            .AsNoTracking()
            .Where(r =>
                r.PatientId == patientId &&
                !r.IsArchived)
            .OrderBy(r => r.TestDate)
            .ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

        return new IndividualPatientRecordReport
        {
            GeneratedAtUtc = DateTime.UtcNow,
            Patient = patient,
            Pregnancies = pregnancies,
            PrenatalVisits = prenatalVisits,
            VitalSigns = vitalSigns,
            LaboratoryResults = laboratoryResults
        };
    }

    public async Task<PrenatalCareReport> GetPrenatalCareReportAsync(
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        string? searchTerm = null,
        CancellationToken cancellationToken = default)
    {
        if (startDate.HasValue &&
            endDate.HasValue &&
            endDate.Value < startDate.Value)
        {
            throw new ArgumentException(
                "The end date cannot be earlier than the start date.");
        }

        string search = searchTerm?.Trim().ToLowerInvariant() ?? string.Empty;

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        IQueryable<PrenatalVisit> query = dbContext.PrenatalVisits
            .AsNoTracking()
            .Include(visit => visit.Pregnancy)
                .ThenInclude(pregnancy => pregnancy.Patient)
            .Include(visit => visit.VitalSigns
                .Where(vitalSign => !vitalSign.IsArchived));

        // Filter by prenatal visit date.
        if (startDate.HasValue)
        {
            query = query.Where(visit =>
                visit.VisitDate >= startDate.Value);
        }

        if (endDate.HasValue)
        {
            query = query.Where(visit =>
                visit.VisitDate <= endDate.Value);
        }

        // Search by patient number or patient name.
        if (search.Length > 0)
        {
            query = query.Where(visit =>
                visit.Pregnancy.Patient.PatientNumber
                    .ToLower().Contains(search) ||

                visit.Pregnancy.Patient.FirstName
                    .ToLower().Contains(search) ||

                visit.Pregnancy.Patient.LastName
                    .ToLower().Contains(search) ||

                (visit.Pregnancy.Patient.MiddleName != null &&
                 visit.Pregnancy.Patient.MiddleName
                    .ToLower().Contains(search)) ||

                ((
                    visit.Pregnancy.Patient.FirstName + " " +
                    (visit.Pregnancy.Patient.MiddleName ?? "") + " " +
                    visit.Pregnancy.Patient.LastName
                ).ToLower().Contains(search))
            );
        }

        var prenatalVisits = await query
            .OrderBy(visit => visit.VisitDate)
            .ThenBy(visit => visit.Id)
            .ToListAsync(cancellationToken);

        return new PrenatalCareReport
        {
            GeneratedAtUtc = DateTime.UtcNow,
            StartDate = startDate,
            EndDate = endDate,
            SearchTerm = searchTerm?.Trim(),
            PrenatalVisits = prenatalVisits
        };
    }

    public async Task<int> GetRegistrationCountForClinicActivityReportAsync(
        DateTime? startUtc,
        DateTime? endUtcExclusive,
        CancellationToken cancellationToken = default)
    {
        if (startUtc.HasValue &&
            endUtcExclusive.HasValue &&
            endUtcExclusive.Value <= startUtc.Value)
        {
            throw new ArgumentException(
                "The end date must be later than the start date.");
        }

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        var query = dbContext.Patients
            .AsNoTracking()
            .AsQueryable();

        if (startUtc.HasValue)
        {
            query = query.Where(patient =>
                patient.CreatedAtUtc >= startUtc.Value);
        }

        if (endUtcExclusive.HasValue)
        {
            query = query.Where(patient =>
                patient.CreatedAtUtc < endUtcExclusive.Value);
        }

        return await query.CountAsync(cancellationToken);
    }

    public async Task<List<DateTime>> GetRegistrationDatesForClinicActivityReportAsync(
        DateTime? startUtc,
        DateTime? endUtcExclusive,
        CancellationToken cancellationToken = default)
    {
        if (startUtc.HasValue &&
            endUtcExclusive.HasValue &&
            endUtcExclusive.Value <= startUtc.Value)
        {
            throw new ArgumentException(
                "The end date must be later than the start date.");
        }

        await using var dbContext =
            await CreateDbContextAsync(cancellationToken);

        var query = dbContext.Patients
            .AsNoTracking()
            .AsQueryable();

        if (startUtc.HasValue)
        {
            query = query.Where(patient =>
                patient.CreatedAtUtc >= startUtc.Value);
        }

        if (endUtcExclusive.HasValue)
        {
            query = query.Where(patient =>
                patient.CreatedAtUtc < endUtcExclusive.Value);
        }

        return await query
            .OrderBy(patient => patient.CreatedAtUtc)
            .Select(patient => patient.CreatedAtUtc)
            .ToListAsync(cancellationToken);
    }
}
