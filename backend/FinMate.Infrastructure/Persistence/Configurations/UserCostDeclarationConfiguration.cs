using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinMate.Infrastructure.Persistence.Configurations;

public class UserCostDeclarationConfiguration : IEntityTypeConfiguration<UserCostDeclaration>
{
    public void Configure(EntityTypeBuilder<UserCostDeclaration> builder)
    {
        builder.ToTable("user_cost_declarations", t => t.HasCheckConstraint(
            "chk_user_cost_declarations_saving", "saving_amount_cents IS NULL OR saving_amount_cents >= 0"));
        builder.HasKey(d => d.UserId);
        builder.Property(d => d.UserId).HasColumnName("user_id").ValueGeneratedNever();
        builder.Property(d => d.DebtConfirmed).HasColumnName("debt_confirmed").IsRequired();
        builder.Property(d => d.FixedConfirmed).HasColumnName("fixed_confirmed").IsRequired();
        builder.Property(d => d.IrregularConfirmed).HasColumnName("irregular_confirmed").IsRequired();
        builder.Property(d => d.SavingConfirmed).HasColumnName("saving_confirmed").IsRequired();
        builder.Property(d => d.SavingAmountCents).HasColumnName("saving_amount_cents");
        builder.Property(d => d.UpdatedAt).HasColumnName("updated_at").IsRequired();
        builder.HasOne<User>().WithOne().HasForeignKey<UserCostDeclaration>(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
