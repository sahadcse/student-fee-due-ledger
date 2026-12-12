using Ledger.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Ledger.Infrastructure.Persistence.Configurations;

internal sealed class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> b)
    {
        b.ToTable("branches", t => t.HasCheckConstraint("ck_branches_name_length", "char_length(name) <= 150"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.Name).HasColumnName("name").HasColumnType("citext").IsRequired();
        b.Property(x => x.BranchCode).HasColumnName("branch_code").HasMaxLength(3).IsFixedLength().IsRequired();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_branches_name");
        b.HasIndex(x => x.BranchCode).IsUnique().HasDatabaseName("ux_branches_branch_code");
    }
}

internal sealed class BranchReceiptCounterConfiguration : IEntityTypeConfiguration<BranchReceiptCounter>
{
    public void Configure(EntityTypeBuilder<BranchReceiptCounter> b)
    {
        b.ToTable("branch_receipt_counters", t =>
            t.HasCheckConstraint("ck_branch_receipt_counters_last_sequence", "last_sequence >= 0 AND last_sequence <= 9999999"));
        b.HasKey(x => x.BranchId);
        b.Property(x => x.BranchId).HasColumnName("branch_id").ValueGeneratedNever();
        b.Property(x => x.LastSequence).HasColumnName("last_sequence").IsRequired();
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TrainingProgramConfiguration : IEntityTypeConfiguration<TrainingProgram>
{
    public void Configure(EntityTypeBuilder<TrainingProgram> b)
    {
        b.ToTable("programs", t => t.HasCheckConstraint("ck_programs_name_length", "char_length(name) <= 200"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.Name).HasColumnName("name").HasColumnType("citext").IsRequired();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasIndex(x => x.Name).IsUnique().HasDatabaseName("ux_programs_name");

        b.HasMany(x => x.Courses).WithOne().HasForeignKey(c => c.ProgramId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Courses).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class CourseConfiguration : IEntityTypeConfiguration<Course>
{
    public void Configure(EntityTypeBuilder<Course> b)
    {
        b.ToTable("courses", t =>
        {
            t.HasCheckConstraint("ck_courses_current_fee", "current_fee > 0");
            t.HasCheckConstraint("ck_courses_name_length", "char_length(name) <= 200");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.ProgramId).HasColumnName("program_id");
        b.Property(x => x.Name).HasColumnName("name").HasColumnType("citext").IsRequired();
        b.Property(x => x.CurrentFee).HasColumnName("current_fee");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.HasIndex(x => new { x.ProgramId, x.Name }).IsUnique().HasDatabaseName("ux_courses_program_id_name");
    }
}

internal sealed class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> b)
    {
        b.ToTable("students", t =>
            t.HasCheckConstraint("ck_students_discount_percent", "discount_percent >= 0 AND discount_percent <= 100"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.EnrolledBranchId).HasColumnName("enrolled_branch_id");
        b.Property(x => x.ProgramId).HasColumnName("program_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        b.Property(x => x.Mobile).HasColumnName("mobile").HasMaxLength(30).IsRequired();
        b.Property(x => x.DiscountPercent).HasColumnName("discount_percent").HasPrecision(5, 2);
        b.Property(x => x.TotalFee).HasColumnName("total_fee");
        b.Property(x => x.TotalDiscount).HasColumnName("total_discount");
        b.Property(x => x.TotalPayable).HasColumnName("total_payable");
        b.Property(x => x.EnrolledAt).HasColumnName("enrolled_at");

        b.HasIndex(x => x.Mobile).HasDatabaseName("ix_students_mobile");
        b.HasIndex(x => x.Name).HasDatabaseName("ix_students_name");
        b.HasIndex(x => new { x.EnrolledBranchId, x.ProgramId }).HasDatabaseName("ix_students_enrolled_branch_id_program_id");

        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.EnrolledBranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<TrainingProgram>().WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.EnrolledCourses).WithOne().HasForeignKey(c => c.StudentId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.EnrolledCourses).UsePropertyAccessMode(PropertyAccessMode.Field);

        b.HasMany(x => x.Payments).WithOne().HasForeignKey(p => p.StudentId).OnDelete(DeleteBehavior.Restrict);
        b.Navigation(x => x.Payments).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StudentCourseConfiguration : IEntityTypeConfiguration<StudentCourse>
{
    public void Configure(EntityTypeBuilder<StudentCourse> b)
    {
        b.ToTable("student_courses");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.StudentId).HasColumnName("student_id");
        b.Property(x => x.CourseId).HasColumnName("course_id");
        b.Property(x => x.CourseNameSnapshot).HasColumnName("course_name_snapshot").HasMaxLength(200).IsRequired();
        b.Property(x => x.FeeSnapshot).HasColumnName("fee_snapshot");
        b.Property(x => x.AllocatedDiscount).HasColumnName("allocated_discount");
        b.Property(x => x.PayableSnapshot).HasColumnName("payable_snapshot");
        b.HasIndex(x => new { x.StudentId, x.CourseId }).IsUnique().HasDatabaseName("ux_student_courses_student_id_course_id");
        b.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("payments", t => t.HasCheckConstraint("ck_payments_amount", "amount > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.StudentId).HasColumnName("student_id");
        b.Property(x => x.BranchId).HasColumnName("branch_id");
        b.Property(x => x.ReceiptNumber).HasColumnName("receipt_number").HasMaxLength(10).IsFixedLength().IsRequired();
        b.Property(x => x.Amount).HasColumnName("amount");
        b.Property(x => x.ReceivedAt).HasColumnName("received_at");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100);

        b.HasIndex(x => x.ReceiptNumber).IsUnique().HasDatabaseName("ux_payments_receipt_number");
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasFilter("idempotency_key IS NOT NULL").HasDatabaseName("ux_payments_idempotency_key");
        b.HasIndex(x => x.StudentId).HasDatabaseName("ix_payments_student_id");
        b.HasIndex(x => new { x.BranchId, x.ReceivedAt }).HasDatabaseName("ix_payments_branch_id_received_at");

        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);

        b.HasOne(x => x.Reversal).WithOne().HasForeignKey<PaymentReversal>(r => r.PaymentId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PaymentReversalConfiguration : IEntityTypeConfiguration<PaymentReversal>
{
    public void Configure(EntityTypeBuilder<PaymentReversal> b)
    {
        b.ToTable("payment_reversals");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.PaymentId).HasColumnName("payment_id");
        b.Property(x => x.ReversedByBranchId).HasColumnName("reversed_by_branch_id");
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        b.Property(x => x.ReversedAt).HasColumnName("reversed_at");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100);

        b.HasIndex(x => x.PaymentId).IsUnique().HasDatabaseName("ux_payment_reversals_payment_id");
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasFilter("idempotency_key IS NOT NULL").HasDatabaseName("ux_payment_reversals_idempotency_key");
        b.HasIndex(x => x.ReversedAt).HasDatabaseName("ix_payment_reversals_reversed_at");

        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.ReversedByBranchId).OnDelete(DeleteBehavior.Restrict);
    }
}
